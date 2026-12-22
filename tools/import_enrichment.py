#!/usr/bin/env python3
"""Importa in AntiCrm i risultati delle cache del progetto di arricchimento originale.

La scrittura passa dall'API HTTP di AntiCrm, non dal file SQLite: in questo modo
restano attive validazione, permessi, chiavi CRM, FTS, storico e concorrenza
ottimistica.

La regola di merge è volutamente conservativa:

* una Partita IVA riconosce l'Azienda;
* per ogni campo si scrive solo se il valore attuale è vuoto;
* un campo già valorizzato non viene mai sovrascritto;
* i Contatti vengono riconosciuti prima per LinkedIn/email e poi per nome;
* le persone raccolte nella lista LinkedIn vengono importate tutte, salvo
  ``--target-only``;
* prima dell'eventuale scrittura viene prodotto un foglio Excel con tutte le
  differenze tra cache e AntiCrm.

Senza ``--apply`` lo script è una preview locale: legge AntiCrm e scrive solo
il report Excel. Con ``--apply`` usa il wizard di import di AntiCrm per le
Aziende (una sola operazione atomica per il lotto) e le API CRUD per i Contatti.
Le richieste di scrittura richiedono un utente Admin.

Esempi:

    python3 tools/import_enrichment.py \
      --source-dir /path/to/lead-list-enrichment \
      --report /tmp/anticrm-differenze.xlsx

    ANTICRM_EMAIL=admin@anticrm.local ANTICRM_PASSWORD='...' \
    python3 tools/import_enrichment.py --apply \
      --source-dir /path/to/lead-list-enrichment \
      --report /tmp/anticrm-differenze.xlsx

Dipendenze: ``requests`` e ``openpyxl``. Non importare questo modulo da
``enrich.py``: le cache hanno avuto più formati nel tempo e questo script li
normalizza senza eseguire codice di ricerca o usare segreti LinkedIn/LLM.
"""

from __future__ import annotations

import argparse
import collections
import getpass
import json
import os
import re
import sys
import time
import unicodedata
from dataclasses import dataclass, field
from datetime import datetime
from decimal import Decimal, InvalidOperation
from io import BytesIO
from pathlib import Path
from typing import Any, Iterable
from urllib.parse import urlparse

import requests

try:
    from openpyxl import Workbook
    from openpyxl.styles import Alignment, Font, PatternFill
    from openpyxl.utils import get_column_letter
except ImportError as exc:  # pragma: no cover - messaggio operativo
    raise SystemExit("Installa openpyxl: python3 -m pip install openpyxl") from exc


NOT_FOUND = "non trovato con sufficiente confidenza"
PLACEHOLDERS = {
    "",
    "--",
    "-",
    "n/a",
    "na",
    "n.d.",
    "nd",
    "nessuna",
    "nessuno",
    NOT_FOUND,
    "non trovato",
    "non trovata",
    "non trovati",
    "non trovate",
    "non verificato",
    "non verificata",
    "non verificati",
    "non verificate",
    "non disponibile",
    "non disponibili",
    "non rilevato",
    "non rilevata",
    "non rilevati",
    "non rilevate",
}
NEGATIVE_PREFIXES = (
    "non trovato",
    "non trovata",
    "non trovati",
    "non trovate",
    "non verificato",
    "non verificata",
    "non verificati",
    "non verificate",
    "non disponibile",
    "non disponibili",
    "non rilevato",
    "non rilevata",
    "non rilevati",
    "non rilevate",
    "nessuna descrizione",
    "nessuna competenza",
    "nessuna partnership",
    "nessuna fonte",
    "nessun gruppo",
)

# Chiavi che il writer di AntiCrm accetta. Le custom vengono filtrate ancora
# contro il catalogo restituito dall'API, così un campo disattivato non produce
# un errore a metà import.
COMPANY_CORE_KEYS = {
    "partitaIva",
    "ragioneSociale",
    "fatturato",
    "sito",
    "telefono",
    "citta",
    "provincia",
    "linkedInAzienda",
    "confidenza",
    "fontePrincipale",
    "note",
}
CONTACT_CORE_KEYS = {
    "nome",
    "cognome",
    "nomeCompleto",
    "ruolo",
    "email",
    "tipoEmail",
    "telefono",
    "linkedIn",
    "note",
}

# I nomi sono quelli creati dal seeder di AntiCrm. Le varianti coprono i file
# prodotti da enrich.py e da enrich_companies.py nelle diverse campagne.
CUSTOM_ALIASES = {
    "custom.stato_verifica_sito": ("stato_verifica_sito",),
    "custom.ragione_sociale_verificata": ("ragione_sociale_verificata",),
    "custom.localita_verificata": ("localita_verificata",),
    "custom.descrizione_servizi": ("descrizione_servizi", "descrizione"),
    "custom.competenze_data_database": ("competenze_data_e_database",),
    "custom.partnership_tecnologiche": (
        "partnership_tecnologiche",
        "partnership_teccnologiche",
    ),
    "custom.appartenenza_gruppo": (
        "appartenenza_gruppo",
        "appartenenza_gruppo",
        "appartenanza_gruppo",
    ),
    "custom.fonti": ("fonti",),
    "custom.siti_candidati": ("siti_candidati",),
    "custom.dipendenti": ("dipendenti", "employees"),
}

IMPORTABLE_COMPANY_KEYS = COMPANY_CORE_KEYS | {
    "custom.stato_verifica_sito",
    "custom.ragione_sociale_verificata",
    "custom.localita_verificata",
    "custom.descrizione_servizi",
    "custom.competenze_data_database",
    "custom.partnership_tecnologiche",
    "custom.appartenenza_gruppo",
    "custom.fonti",
    "custom.siti_candidati",
    "custom.dipendenti",
    "chiave.reportaziende_url",
    "chiave.dominio_sito",
}

FIELD_LABELS = {
    "partitaIva": "Partita IVA",
    "ragioneSociale": "Ragione sociale",
    "fatturato": "Fatturato",
    "sito": "Sito",
    "telefono": "Telefono azienda",
    "citta": "Città",
    "provincia": "Provincia",
    "linkedInAzienda": "LinkedIn aziendale",
    "confidenza": "Confidenza",
    "fontePrincipale": "Fonte principale",
    "note": "Note azienda",
    "custom.stato_verifica_sito": "Stato verifica sito",
    "custom.ragione_sociale_verificata": "Ragione sociale verificata",
    "custom.localita_verificata": "Località verificata",
    "custom.descrizione_servizi": "Descrizione servizi",
    "custom.competenze_data_database": "Competenze data e database",
    "custom.partnership_tecnologiche": "Partnership tecnologiche",
    "custom.appartenenza_gruppo": "Appartenenza gruppo",
    "custom.fonti": "Fonti",
    "custom.siti_candidati": "Siti candidati",
    "custom.dipendenti": "Dipendenti",
    "chiave.reportaziende_url": "Scheda reportaziende.it",
    "chiave.dominio_sito": "Dominio sito",
    "nomeCompleto": "Nome completo",
    "nome": "Nome",
    "cognome": "Cognome",
    "ruolo": "Ruolo",
    "email": "Email",
    "tipoEmail": "Tipo email",
    "linkedIn": "LinkedIn",
    "note_contatto": "Note contatto",
}

IMPORT_HEADERS = {
    "partitaIva": "Partita IVA",
    "ragioneSociale": "Ragione sociale",
    "fatturato": "Fatturato",
    "sito": "Sito",
    "telefono": "Telefono azienda",
    "citta": "Città",
    "provincia": "Provincia",
    "linkedInAzienda": "LinkedIn aziendale",
    "confidenza": "Confidenza",
    "fontePrincipale": "Fonte principale",
    "note": "Note azienda",
    "custom.stato_verifica_sito": "Stato verifica sito",
    "custom.ragione_sociale_verificata": "Ragione sociale verificata",
    "custom.localita_verificata": "Località verificata",
    "custom.descrizione_servizi": "Descrizione servizi",
    "custom.competenze_data_database": "Competenze data e database",
    "custom.partnership_tecnologiche": "Partnership tecnologiche",
    "custom.appartenenza_gruppo": "Appartenenza gruppo",
    "custom.fonti": "Fonti",
    "custom.siti_candidati": "Siti candidati",
    "custom.dipendenti": "Dipendenti",
    "chiave.reportaziende_url": "Scheda reportaziende.it",
    "chiave.dominio_sito": "Dominio sito",
}


@dataclass(frozen=True)
class CacheEntry:
    path: Path
    key: str
    raw: dict[str, Any]
    timestamp: float
    timestamp_text: str


@dataclass
class SourceValue:
    value: str
    source: str


@dataclass
class SourceContact:
    values: dict[str, str]
    source_paths: list[str] = field(default_factory=list)
    target: bool = False
    priority: int | None = None
    alternatives: list[tuple[str, str, str]] = field(default_factory=list)

    def name(self) -> str:
        return self.values.get("nomeCompleto", "")

    def identity_label(self) -> str:
        return self.name() or self.values.get("email", "") or self.values.get("linkedIn", "")


@dataclass
class SourceCompany:
    key: str
    values: dict[str, SourceValue] = field(default_factory=dict)
    contacts: list[SourceContact] = field(default_factory=list)
    source_paths: list[str] = field(default_factory=list)
    alternatives: list[tuple[str, str, str, str]] = field(default_factory=list)
    source_records: int = 0

    @property
    def piva(self) -> str:
        return self.values.get("partitaIva", SourceValue("", "")).value

    @property
    def name(self) -> str:
        return self.values.get("ragioneSociale", SourceValue("", "")).value


@dataclass
class CompanyRecord:
    id: int
    version: int
    crm_key: str
    fields: dict[str, Any]

    @property
    def piva(self) -> str:
        return normalize_piva(self.fields.get("partitaIva"))

    @property
    def name(self) -> str:
        return as_text(self.fields.get("ragioneSociale"))


@dataclass
class ContactRecord:
    id: int
    version: int
    company_id: int
    fields: dict[str, Any]

    @property
    def email(self) -> str:
        return normalize_email(self.fields.get("email"))

    @property
    def linkedin(self) -> str:
        return normalize_url(self.fields.get("linkedIn"))

    @property
    def full_name(self) -> str:
        full = as_text(self.fields.get("nomeCompleto"))
        if full:
            return full
        return " ".join(x for x in [as_text(self.fields.get("nome")), as_text(self.fields.get("cognome"))] if x)


@dataclass
class Difference:
    record_type: str
    piva: str
    company_name: str
    company_id: int | None
    crm_key: str
    contact_name: str
    contact_id: int | None
    field: str
    current: str
    source: str
    action: str
    origin: str


@dataclass
class CompanyPlan:
    source: SourceCompany
    current: CompanyRecord | None
    status: str
    match_reason: str = ""
    import_values: dict[str, str] = field(default_factory=dict)
    direct_values: dict[str, str] = field(default_factory=dict)
    differences: list[Difference] = field(default_factory=list)
    unsupported: list[tuple[str, str]] = field(default_factory=list)
    message: str = ""
    applied: str = ""


@dataclass
class ContactPlan:
    company: SourceCompany
    source: SourceContact
    company_record: CompanyRecord | None
    current: ContactRecord | None
    status: str
    match_reason: str = ""
    update_values: dict[str, str] = field(default_factory=dict)
    differences: list[Difference] = field(default_factory=list)
    message: str = ""
    applied: str = ""


class AntiCrmError(RuntimeError):
    def __init__(self, status: int, message: str, body: Any = None):
        super().__init__(f"HTTP {status}: {message}")
        self.status = status
        self.message = message
        self.body = body


class AntiCrmClient:
    """Client minimale per la sessione web di AntiCrm.

    L'API v1 non espone ancora la scrittura dei Contatti né il wizard di import;
    perciò qui si usa la sessione autenticata dell'applicazione. Il token CSRF
    viene sempre rinnovato dopo il login e allegato alle mutazioni.
    """

    def __init__(self, base_url: str, timeout: float = 90.0, retries: int = 3):
        self.base = base_url.rstrip("/")
        self.timeout = timeout
        self.retries = retries
        self.session = requests.Session()

    def _csrf(self) -> None:
        self._request("GET", "/api/auth/csrf", _csrf=False)

    def login(self, email: str, password: str) -> dict[str, Any]:
        self._csrf()
        me = self._request(
            "POST",
            "/api/auth/login",
            json={"email": email, "password": password, "ricordami": False},
        )
        self._csrf()
        if not me.get("isAdmin") and "Admin" not in (me.get("ruoli") or []):
            raise RuntimeError("L'utente AntiCrm deve avere il ruolo Admin")
        return me

    def logout(self) -> None:
        try:
            self._request("POST", "/api/auth/logout")
        except Exception:
            pass

    def _request(self, method: str, path: str, *, _csrf: bool = True, **kwargs: Any) -> Any:
        url = f"{self.base}{path}"
        headers = dict(kwargs.pop("headers", {}) or {})
        if _csrf and method.upper() not in {"GET", "HEAD", "OPTIONS"}:
            headers["X-XSRF-TOKEN"] = self.session.cookies.get("XSRF-TOKEN", "")
        if "json" in kwargs:
            headers.setdefault("Content-Type", "application/json")

        last: Exception | None = None
        for attempt in range(self.retries + 1):
            try:
                response = self.session.request(
                    method,
                    url,
                    headers=headers,
                    timeout=self.timeout,
                    **kwargs,
                )
                if response.status_code == 429 and attempt < self.retries:
                    retry_after = response.headers.get("Retry-After")
                    try:
                        delay = max(float(retry_after), 1.0) if retry_after else 61.0
                    except ValueError:
                        delay = 61.0
                    print(f"Rate limit API: attendo {delay:.0f}s", file=sys.stderr)
                    time.sleep(delay)
                    continue
                if response.status_code in {502, 503, 504} and attempt < self.retries:
                    time.sleep(2**attempt)
                    continue
                if response.status_code >= 400:
                    try:
                        body = response.json()
                    except ValueError:
                        body = response.text[:1000]
                    message = body.get("message", response.text[:300]) if isinstance(body, dict) else str(body)
                    # Un token CSRF scaduto può capitare dopo una sessione lunga.
                    if response.status_code == 400 and "sicurezza" in message.lower() and attempt < self.retries:
                        self._csrf()
                        headers["X-XSRF-TOKEN"] = self.session.cookies.get("XSRF-TOKEN", "")
                        continue
                    raise AntiCrmError(response.status_code, message, body)
                if response.status_code == 204 or not response.content:
                    return None
                content_type = response.headers.get("Content-Type", "")
                if "json" in content_type:
                    return response.json()
                return response
            except (requests.RequestException, AntiCrmError) as exc:
                last = exc
                if isinstance(exc, AntiCrmError) or attempt >= self.retries:
                    raise
                time.sleep(2**attempt)
        assert last is not None
        raise last

    def catalog(self, entity: str) -> list[dict[str, Any]]:
        return self._request("GET", f"/api/catalogo/{entity}")

    def query_all(self, path: str, columns: list[str]) -> list[dict[str, Any]]:
        first = self._request(
            "POST",
            path,
            json={"columns": columns, "page": 1, "pageSize": 500},
        )
        rows = list(first.get("rows") or [])
        total = int(first.get("total") or len(rows))
        page = 2
        while len(rows) < total:
            page_rows = self._request(
                "POST",
                path,
                json={
                    "columns": columns,
                    "page": page,
                    "pageSize": 500,
                },
            ).get("rows") or []
            if not page_rows:
                break
            rows.extend(page_rows)
            page += 1
        return rows[:total]

    def update_company(self, record: CompanyRecord, values: dict[str, str]) -> dict[str, Any]:
        return self._request(
            "PUT",
            f"/api/aziende/{record.id}",
            json={"version": record.version, "campi": values},
        )

    def create_company(self, values: dict[str, str]) -> dict[str, Any]:
        return self._request("POST", "/api/aziende", json={"campi": values})

    def update_contact(self, record: ContactRecord, values: dict[str, str]) -> dict[str, Any]:
        return self._request(
            "PUT",
            f"/api/contatti/{record.id}",
            json={"version": record.version, "campi": values},
        )

    def create_contact(self, company_id: int, values: dict[str, str]) -> dict[str, Any]:
        return self._request(
            "POST",
            "/api/contatti",
            json={"aziendaId": company_id, "campi": values},
        )

    def upload_import(self, content: bytes, filename: str) -> dict[str, Any]:
        return self._request(
            "POST",
            "/api/import/upload",
            files={
                "file": (
                    filename,
                    content,
                    "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                )
            },
        )

    def analyse_import(self, config: dict[str, Any]) -> dict[str, Any]:
        return self._request("POST", "/api/import/analizza", json=config)

    def apply_import(self, lot_id: int) -> dict[str, Any]:
        return self._request("POST", f"/api/import/{lot_id}/applica")

    def import_rows(self, plans: list[CompanyPlan], writable: set[str], *, continue_on_errors: bool = False) -> dict[str, Any] | None:
        rows = [p for p in plans if any(k != "partitaIva" for k in p.import_values) or p.current is None]
        if not rows:
            return None

        keys = ["partitaIva"] + [k for k in sorted(writable) if k != "partitaIva" and k in IMPORT_HEADERS]
        # L'ordine rende il file stabile e leggibile, evitando un ordinamento
        # alfabetico poco naturale nella copia dell'import wizard.
        ordered = [
            "partitaIva",
            "ragioneSociale",
            "fatturato",
            "sito",
            "telefono",
            "citta",
            "provincia",
            "linkedInAzienda",
            "confidenza",
            "fontePrincipale",
            "note",
            "custom.stato_verifica_sito",
            "custom.ragione_sociale_verificata",
            "custom.localita_verificata",
            "custom.descrizione_servizi",
            "custom.competenze_data_database",
            "custom.partnership_tecnologiche",
            "custom.appartenenza_gruppo",
            "custom.fonti",
            "custom.siti_candidati",
            "custom.dipendenti",
            "chiave.reportaziende_url",
            "chiave.dominio_sito",
        ]
        keys = [k for k in ordered if k == "partitaIva" or k in writable]
        wb = Workbook()
        ws = wb.active
        ws.title = "Aziende"
        ws.append([IMPORT_HEADERS[k] for k in keys])
        for plan in rows:
            ws.append([plan.source.piva if k == "partitaIva" else plan.import_values.get(k, "") for k in keys])
        for cell in ws[1]:
            cell.font = Font(bold=True, color="FFFFFF")
            cell.fill = PatternFill("solid", fgColor="1F4E78")
        ws.freeze_panes = "A2"
        ws.auto_filter.ref = ws.dimensions
        for i, key in enumerate(keys, 1):
            ws.column_dimensions[get_column_letter(i)].width = min(max(len(IMPORT_HEADERS[key]) + 2, 14), 42)

        buffer = BytesIO()
        wb.save(buffer)
        upload = self.upload_import(buffer.getvalue(), "anticrm-enrichment-aziende.xlsx")
        file_id = upload["fileId"]
        mapping = [{"colonna": i, "target": f"azienda.{key}"} for i, key in enumerate(keys)]
        config = {
            "fileId": file_id,
            "nomeFile": "anticrm-enrichment-aziende.xlsx",
            "foglio": None,
            "mapping": mapping,
            "trasformazioni": [],
            "chiave": "partitaIva",
            "modalita": "Upsert",
            "svuotaCelleVuote": False,
            "svuotaVuotiPerColonna": {},
            "creaQualifiche": False,
            "calcolati": [],
        }
        lotto = self.analyse_import(config)
        if (lotto.get("errori") or 0) and not continue_on_errors:
            raise RuntimeError(
                f"L'anteprima AntiCrm contiene {lotto['errori']} righe in errore/conflitto; "
                f"non applico il lotto {lotto['id']}. Usa --continue-on-import-errors solo dopo averlo analizzato."
            )
        return self.apply_import(int(lotto["id"]))


# ----------------------------- cache --------------------------------------


def as_text(value: Any) -> str:
    if value is None:
        return ""
    if isinstance(value, bool):
        return "true" if value else "false"
    if isinstance(value, (list, tuple)):
        return "; ".join(as_text(x) for x in value if as_text(x))
    if isinstance(value, dict):
        return json.dumps(value, ensure_ascii=False, sort_keys=True)
    return str(value).strip()


def clean(value: Any, *, preserve_placeholder: bool = False) -> str:
    text = as_text(value).strip()
    if preserve_placeholder:
        return text
    normalized = text.casefold()
    if normalized in PLACEHOLDERS or normalized.startswith(NOT_FOUND) or normalized.startswith(NEGATIVE_PREFIXES):
        return ""
    return text


def normalize_piva(value: Any) -> str:
    text = clean(value, preserve_placeholder=True).upper()
    return re.sub(r"[^A-Z0-9]", "", text)


def canonical_piva(value: Any) -> str:
    piva = normalize_piva(value)
    # Le P.IVA italiane hanno 11 cifre; alcune cache storiche hanno perso lo
    # zero iniziale in una chiave numerica di 10 cifre.
    return piva.zfill(11) if piva.isdigit() and len(piva) == 10 else piva


def is_acceptable_piva(value: Any) -> bool:
    piva = canonical_piva(value)
    if piva.isdigit():
        return len(piva) == 11
    return 4 <= len(piva) <= 15 and len(piva) >= 2 and piva[:2].isalpha() and piva[:2].isupper()


def normalize_email(value: Any) -> str:
    return clean(value).casefold()


def normalize_url(value: Any) -> str:
    text = clean(value).lower()
    if not text:
        return ""
    if not re.match(r"^[a-z][a-z0-9+.-]*://", text):
        text = "https://" + text
    parsed = urlparse(text)
    host = parsed.netloc.removeprefix("www.")
    path = parsed.path.rstrip("/")
    return f"{host}{path}".rstrip("/")


def normalize_domain(value: Any) -> str:
    text = clean(value).lower()
    if not text:
        return ""
    if "://" not in text:
        text = "https://" + text
    host = urlparse(text).hostname or ""
    return host.removeprefix("www.").lower()


def normalize_name(value: Any) -> str:
    text = clean(value).casefold()
    text = unicodedata.normalize("NFKD", text)
    text = "".join(ch for ch in text if not unicodedata.combining(ch))
    text = re.sub(r"[^a-z0-9]+", " ", text)
    return " ".join(text.split())


def normalize_phone(value: Any) -> str:
    text = clean(value)
    return re.sub(r"\D", "", text)


def decimal_text(value: Any) -> str:
    text = clean(value).upper().replace("EUR", "").replace("€", "").replace(" ", "")
    if not text:
        return ""
    # I file italiani usano 1.234.567,89; i file export usano anche 1234567.89.
    if "," in text and "." in text:
        text = text.replace(".", "").replace(",", ".")
    elif "," in text:
        text = text.replace(",", ".")
    elif text.count(".") > 1 or re.search(r"\.\d{3}$", text):
        text = text.replace(".", "")
    try:
        value_decimal = Decimal(text)
    except InvalidOperation:
        return clean(value)
    return format(value_decimal, "f").rstrip("0").rstrip(".") or "0"


def compare_value(field_name: str, value: Any) -> str:
    text = as_text(value)
    if field_name in {"partitaIva"}:
        return normalize_piva(text)
    if field_name in {"email"}:
        return normalize_email(text)
    if field_name in {"sito", "linkedInAzienda", "linkedIn", "fontePrincipale", "chiave.dominio_sito"}:
        return normalize_url(text)
    if field_name == "chiave.reportaziende_url":
        return normalize_url(text)
    if field_name in {"telefono"}:
        return normalize_phone(text)
    if field_name in {"fatturato", "custom.dipendenti"}:
        return decimal_text(text)
    return normalize_name(text) if field_name in {"ragioneSociale", "nomeCompleto", "nome", "cognome"} else " ".join(text.casefold().split())


def is_blank(value: Any) -> bool:
    return not clean(value, preserve_placeholder=True)


def parse_timestamp(value: Any) -> float:
    text = as_text(value)
    if not text:
        return 0.0
    try:
        return datetime.fromisoformat(text.replace("Z", "+00:00")).timestamp()
    except ValueError:
        return 0.0


def path_timestamp(raw: dict[str, Any]) -> tuple[float, str]:
    values: list[str] = []
    for key in ("updated_at", "finished_at"):
        if raw.get(key):
            values.append(as_text(raw[key]))
    for phase_name in ("fase1", "fase2"):
        phase = raw.get(phase_name) or {}
        if isinstance(phase, dict) and phase.get("finished_at"):
            values.append(as_text(phase["finished_at"]))
    parsed = [(parse_timestamp(v), v) for v in values]
    return max(parsed, default=(0.0, ""))


def cache_key(raw: dict[str, Any], path: Path) -> str:
    inp = raw.get("input") or {}
    return canonical_piva(inp.get("partita_iva") or inp.get("key") or path.stem) or path.stem


def load_cache_entries(source_dir: Path) -> list[CacheEntry]:
    entries: list[CacheEntry] = []
    dirs = sorted(p for p in source_dir.iterdir() if p.is_dir() and p.name.startswith("cache"))
    if not dirs:
        raise RuntimeError(f"Nessuna cartella cache* trovata in {source_dir}")
    for directory in dirs:
        for path in sorted(directory.glob("*.json")):
            try:
                raw = json.loads(path.read_text(encoding="utf-8"))
            except (OSError, json.JSONDecodeError) as exc:
                print(f"warning: cache illeggibile {path}: {exc}", file=sys.stderr)
                continue
            if not isinstance(raw, dict):
                continue
            timestamp, timestamp_text = path_timestamp(raw)
            entries.append(CacheEntry(path, cache_key(raw, path), raw, timestamp, timestamp_text))
    if not entries:
        raise RuntimeError(f"Nessun file JSON in {source_dir}/cache*")
    return entries


def payloads_for(entry: CacheEntry) -> list[tuple[dict[str, Any], str]]:
    raw = entry.raw
    result: list[tuple[dict[str, Any], str]] = []
    top = raw.get("payload")
    if isinstance(top, dict):
        result.append((top, f"{entry.path}:payload"))
    phase2 = raw.get("fase2")
    if isinstance(phase2, dict) and isinstance(phase2.get("payload"), dict):
        result.append((phase2["payload"], f"{entry.path}:fase2.payload"))
    phase1 = raw.get("fase1")
    if isinstance(phase1, dict) and isinstance(phase1.get("payload"), dict):
        result.append((phase1["payload"], f"{entry.path}:fase1.payload"))
    return result


def first_payload_value(payloads: list[tuple[dict[str, Any], str]], keys: Iterable[str]) -> SourceValue | None:
    wanted = tuple(keys)
    for payload, source in payloads:
        for key in wanted:
            value = clean(payload.get(key))
            if value:
                return SourceValue(value, source)
    return None


def first_input_value(entry: CacheEntry, keys: Iterable[str]) -> SourceValue | None:
    inp = entry.raw.get("input") or {}
    for key in keys:
        value = clean(inp.get(key))
        if value:
            return SourceValue(value, f"{entry.path}:input.{key}")
    return None


def site_from_entry(entry: CacheEntry, payloads: list[tuple[dict[str, Any], str]], *, include_unverified: bool = False) -> SourceValue | None:
    status = clean(entry.raw.get("site_status"), preserve_placeholder=True).casefold()
    if not status:
        phase1 = entry.raw.get("fase1") or {}
        status = clean(phase1.get("site_status"), preserve_placeholder=True).casefold() if isinstance(phase1, dict) else ""
    verified = first_payload_value(payloads, ("sito_verificato",))
    if verified and looks_like_url(verified.value):
        return verified
    # Se il motore ha dichiarato no_site/site_unreachable/wrong_company non
    # trasciniamo in AntiCrm il sito fornito in input come se fosse verificato.
    if status and status not in {"match", "corrected"} and not include_unverified:
        return None
    candidate = first_payload_value(payloads, ("sito",))
    if candidate and looks_like_url(candidate.value):
        return candidate
    inp = first_input_value(entry, ("site",))
    if inp and looks_like_url(inp.value) and (not status or include_unverified):
        return inp
    return None


def looks_like_url(value: Any) -> bool:
    text = clean(value)
    return bool(re.match(r"^https?://[^\s]+$", text, re.I))


def province_from(value: str) -> str:
    match = re.search(r"(?:\(|,\s*)([A-Za-z]{2})\)?\s*$", value.strip())
    return match.group(1).upper() if match else ""


def city_from(value: str) -> str:
    text = clean(value)
    if not text:
        return ""
    text = re.sub(r"\s*\([A-Za-z]{2}\)\s*$", "", text).strip()
    return text


def split_name(value: str) -> tuple[str, str]:
    parts = clean(value).split()
    if len(parts) <= 1:
        return (parts[0] if parts else "", "")
    return parts[0], " ".join(parts[1:])


def clean_role(value: Any) -> str:
    return clean(value)


def source_contact_from(
    values: dict[str, Any],
    source: str,
    *,
    target: bool,
    priority: Any = None,
    note: str = "",
) -> SourceContact | None:
    name = clean(values.get("nome_contatto") or values.get("nome_contatto target") or values.get("name"))
    role = clean_role(values.get("ruolo") or values.get("role"))
    email = normalize_email(values.get("email"))
    phone = clean(values.get("telefono") or values.get("phone"))
    linkedin = clean(values.get("linkedin") or values.get("linkedin_contatto") or values.get("linkedin_url"))
    if not name and email:
        name = email
    if not name:
        return None
    try:
        role_priority = int(priority) if priority not in (None, "") else None
    except (TypeError, ValueError):
        role_priority = None
    contact_values = {"nomeCompleto": name}
    if role:
        contact_values["ruolo"] = role
    tipo_email = clean(values.get("tipo_email") or values.get("tipoEmail"))
    if tipo_email:
        contact_values["tipoEmail"] = tipo_email
    if email:
        contact_values["email"] = email
    if phone:
        contact_values["telefono"] = phone
    if linkedin:
        contact_values["linkedIn"] = linkedin
    if note:
        contact_values["note"] = clean(note)
    return SourceContact(contact_values, [source], target, role_priority)


def extract_entry(entry: CacheEntry, *, include_unverified: bool = False) -> SourceCompany:
    payloads = payloads_for(entry)
    source = str(entry.path)
    company = SourceCompany(entry.key, source_paths=[source], source_records=1)

    def put(target: str, candidate: SourceValue | None) -> None:
        if candidate and candidate.value:
            company.values[target] = candidate

    # La chiave di input è l'identità prudente della riga originale. Il
    # modello può riportare una P.IVA corretta, errata o appartenente a una
    # società omonima: la conserviamo solo come informazione della cache, non
    # come chiave di importazione.
    piva = first_input_value(entry, ("partita_iva", "key")) or first_payload_value(payloads, ("partita_iva",))
    if piva:
        put("partitaIva", SourceValue(canonical_piva(piva.value), piva.source))

    name = first_payload_value(payloads, ("ragione_sociale_verificata", "nome_azienda", "name_azienda"))
    if not name:
        name = first_input_value(entry, ("company",))
    put("ragioneSociale", name)

    revenue = first_payload_value(payloads, ("fatturato",)) or first_input_value(entry, ("revenue_eur",))
    if revenue:
        put("fatturato", SourceValue(decimal_text(revenue.value), revenue.source))

    site = site_from_entry(entry, payloads, include_unverified=include_unverified)
    if site:
        put("sito", site)

    city = first_payload_value(payloads, ("citta",))
    if not city:
        localita = first_payload_value(payloads, ("localita_verificata",))
        if localita:
            city = SourceValue(city_from(localita.value), localita.source)
    if not city:
        city = first_input_value(entry, ("city", "City"))
    if city:
        put("citta", SourceValue(city_from(city.value), city.source))

    province = first_payload_value(payloads, ("provincia",))
    if not province:
        localita = first_payload_value(payloads, ("localita_verificata",))
        if localita:
            province = SourceValue(province_from(localita.value), localita.source)
    if province and province.value:
        put("provincia", SourceValue(province.value.upper(), province.source))
    elif city:
        inferred = province_from(city.value)
        if inferred:
            put("provincia", SourceValue(inferred, city.source))

    linkedin_company = first_payload_value(
        payloads,
        (
            "pagina_linkedin_aziendale",
            "pagina LinkedIn aziendale",
            "linkedin_page_aziendale",
            "linkedin_company",
        ),
    )
    put("linkedInAzienda", linkedin_company)
    put("confidenza", first_payload_value(payloads, ("livello_confidenza", "confidenza")))
    put("fontePrincipale", first_payload_value(payloads, ("fonte_principale",)))
    put("telefono", first_payload_value(payloads, ("telefono",)))

    note = first_payload_value(payloads, ("note",))
    put("note", note)

    for target, aliases in CUSTOM_ALIASES.items():
        candidate = first_payload_value(payloads, aliases)
        if target == "custom.dipendenti" and not candidate:
            candidate = first_input_value(entry, ("employees",))
        if target == "custom.siti_candidati" and not candidate:
            phase1 = entry.raw.get("fase1") or {}
            report = phase1.get("reportaziende") if isinstance(phase1, dict) else None
            sites = report.get("site_candidates") if isinstance(report, dict) else None
            if isinstance(sites, list):
                joined = "; ".join(dict.fromkeys(clean(x) for x in sites if clean(x)))
                if joined:
                    candidate = SourceValue(joined, f"{entry.path}:fase1.reportaziende.site_candidates")
        put(target, candidate)

    report_url = first_input_value(entry, ("reportaziende_url",))
    put("chiave.reportaziende_url", report_url)
    if site:
        domain = normalize_domain(site.value)
        if domain:
            put("chiave.dominio_sito", SourceValue(domain, site.source))

    # Referente della fase 2 / payload principale.
    phase2_payloads: list[tuple[dict[str, Any], str]] = []
    raw_phase2 = entry.raw.get("fase2")
    if isinstance(raw_phase2, dict) and isinstance(raw_phase2.get("payload"), dict):
        phase2_payloads.append((raw_phase2["payload"], f"{entry.path}:fase2.payload"))
    phase2_payloads.extend(payloads[:1])
    target_payload: dict[str, Any] = {}
    target_source = source
    for payload, payload_source in phase2_payloads:
        if any(clean(payload.get(k)) for k in ("nome_contatto", "email", "linkedin_contatto", "linkedin", "telefono")):
            target_payload = payload
            target_source = payload_source
            break
    if target_payload:
        contact = source_contact_from(
            {**target_payload, "tipo_email": target_payload.get("tipo_email")},
            target_source,
            target=True,
            note=clean(target_payload.get("note")),
        )
        if contact:
            company.contacts.append(contact)

    # Lista completa delle persone viste su LinkedIn. In cache_fase2 è al
    # livello del record, in cache_companies al livello della fase 2.
    people_lists: list[tuple[list[Any], str]] = []
    if isinstance(entry.raw.get("people"), list):
        people_lists.append((entry.raw["people"], f"{entry.path}:people"))
    if isinstance(raw_phase2, dict) and isinstance(raw_phase2.get("people"), list):
        people_lists.append((raw_phase2["people"], f"{entry.path}:fase2.people"))
    for people, people_source in people_lists:
        for person in people:
            if not isinstance(person, dict):
                continue
            contact = source_contact_from(
                {
                    "name": person.get("name"),
                    "role": person.get("role"),
                    "linkedin_url": person.get("linkedin_url"),
                },
                people_source,
                target=False,
                priority=person.get("role_priority"),
            )
            if contact:
                company.contacts.append(contact)
    return company


def contacts_equivalent(a: SourceContact, b: SourceContact) -> bool:
    a_li = normalize_url(a.values.get("linkedIn"))
    b_li = normalize_url(b.values.get("linkedIn"))
    if a_li and b_li:
        return a_li == b_li
    a_email = normalize_email(a.values.get("email"))
    b_email = normalize_email(b.values.get("email"))
    if a_email and b_email:
        return a_email == b_email
    a_name = normalize_name(a.name())
    b_name = normalize_name(b.name())
    if not a_name or not b_name or a_name != b_name:
        return False
    # Se entrambi hanno un identificatore forte diverso, non fondere due
    # omonimi.
    if a_li and b_li and a_li != b_li:
        return False
    if a_email and b_email and a_email != b_email:
        return False
    return True


def merge_contact(existing: SourceContact, incoming: SourceContact) -> None:
    was_target = existing.target
    existing.target = was_target or incoming.target
    if existing.priority is None or (incoming.priority is not None and incoming.priority < existing.priority):
        existing.priority = incoming.priority
    existing.source_paths.extend(x for x in incoming.source_paths if x not in existing.source_paths)
    for key, value in incoming.values.items():
        if not value:
            continue
        old = existing.values.get(key, "")
        if not old:
            existing.values[key] = value
        elif compare_value(key, old) != compare_value(key, value):
            existing.alternatives.append((key, old, value))
            # Il referente esplicito della fase 2 vince sul ruolo generico
            # della lista LinkedIn; per gli altri campi il record più recente
            # è già stato inserito per primo.
            if incoming.target and not was_target:
                existing.values[key] = value


def merge_source_entries(entries: list[CacheEntry], *, include_unverified: bool = False) -> list[SourceCompany]:
    # La chiave dell'input resta l'identità prudente. Alcune cache storiche
    # hanno però perso lo zero iniziale (gestito da cache_key), oppure hanno
    # riportato la stessa P.IVA verificata in due input diversi: in quest'ultimo
    # caso uniamo i gruppi tramite la P.IVA del payload, senza adottarla alla
    # cieca come chiave finale.
    raw_groups: dict[str, list[tuple[CacheEntry, SourceCompany]]] = collections.defaultdict(list)
    payload_to_raw: dict[str, set[str]] = collections.defaultdict(set)
    for entry in entries:
        one = extract_entry(entry, include_unverified=include_unverified)
        raw_key = entry.key
        raw_groups[raw_key].append((entry, one))
        for payload, _ in payloads_for(entry):
            payload_piva = canonical_piva(payload.get("partita_iva"))
            if payload_piva and is_acceptable_piva(payload_piva):
                payload_to_raw[payload_piva].add(raw_key)

    parent = {key: key for key in raw_groups}

    def root(key: str) -> str:
        while parent[key] != key:
            parent[key] = parent[parent[key]]
            key = parent[key]
        return key

    def union(left: str, right: str) -> None:
        left_root, right_root = root(left), root(right)
        if left_root != right_root:
            parent[right_root] = left_root

    for raw_keys in payload_to_raw.values():
        keys = sorted(raw_keys)
        for other in keys[1:]:
            union(keys[0], other)

    clusters: dict[str, list[tuple[CacheEntry, SourceCompany]]] = collections.defaultdict(list)
    for raw_key, group in raw_groups.items():
        clusters[root(raw_key)].extend(group)

    result: list[SourceCompany] = []
    for cluster_key, group in sorted(clusters.items()):
        # Il record più recente vince quando un campo è presente in più cache;
        # i campi mancanti vengono completati da record precedenti.
        group.sort(key=lambda pair: pair[0].timestamp, reverse=True)
        input_pivas = collections.Counter(canonical_piva(one.piva) for _, one in group if one.piva)
        payload_pivas = collections.Counter(
            canonical_piva(payload.get("partita_iva"))
            for entry, _ in group
            for payload, _ in payloads_for(entry)
            if canonical_piva(payload.get("partita_iva")) and is_acceptable_piva(payload.get("partita_iva"))
        )
        # Se la P.IVA del payload coincide con una P.IVA di input, è un buon
        # segnale per unire due cache duplicate (caso Vista). Altrimenti resta
        # prevalente la chiave originale (caso Genesys/MCG con P.IVA errata).
        matching_payloads = [p for p in payload_pivas if p in input_pivas]
        authoritative = max(matching_payloads, key=lambda p: (payload_pivas[p], input_pivas[p]), default="")
        if not authoritative:
            authoritative = max(input_pivas, key=input_pivas.get, default="")
        if not authoritative:
            authoritative = max(payload_pivas, key=payload_pivas.get, default="")
        key = authoritative or cluster_key

        merged = SourceCompany(key)
        for entry, one in group:
            merged.source_records += 1
            merged.source_paths.extend(x for x in one.source_paths if x not in merged.source_paths)
            for field_name, candidate in one.values.items():
                if not candidate.value:
                    continue
                previous = merged.values.get(field_name)
                if previous is None:
                    merged.values[field_name] = candidate
                elif compare_value(field_name, previous.value) != compare_value(field_name, candidate.value):
                    merged.alternatives.append((field_name, previous.value, candidate.value, candidate.source))
            for incoming in one.contacts:
                found = next((c for c in merged.contacts if contacts_equivalent(c, incoming)), None)
                if found is None:
                    merged.contacts.append(incoming)
                else:
                    merge_contact(found, incoming)
        if authoritative:
            piva_source = next((candidate.source for _, one in group for candidate in [one.values.get("partitaIva")] if candidate and candidate.value), "; ".join(merged.source_paths[:1]))
            previous_piva = merged.values.get("partitaIva")
            if previous_piva and previous_piva.value != authoritative:
                merged.alternatives.append(("partitaIva", authoritative, previous_piva.value, previous_piva.source))
            merged.values["partitaIva"] = SourceValue(authoritative, piva_source)
        merged.source_paths = list(dict.fromkeys(merged.source_paths))
        # Prima il referente esplicito, poi priorità LinkedIn, poi il nome.
        merged.contacts.sort(key=lambda c: (not c.target, c.priority is None, c.priority or 9999, normalize_name(c.name())))
        result.append(merged)
    return result


# ----------------------------- AntiCrm state -------------------------------


def catalog_keys(catalog: list[dict[str, Any]]) -> set[str]:
    return {as_text(item.get("key")) for item in catalog if item.get("key")}


def build_company_records(rows: list[dict[str, Any]], columns: list[str]) -> list[CompanyRecord]:
    records: list[CompanyRecord] = []
    for row in rows:
        try:
            record_id = int(row.get("id"))
        except (TypeError, ValueError):
            continue
        records.append(
            CompanyRecord(
                record_id,
                int(row.get("version") or 0),
                as_text(row.get("crmKey")),
                {key: row.get(key) for key in columns},
            )
        )
    return records


def build_contact_records(rows: list[dict[str, Any]], columns: list[str]) -> list[ContactRecord]:
    records: list[ContactRecord] = []
    for row in rows:
        try:
            record_id = int(row.get("id"))
            company_id = int(row.get("aziendaId"))
        except (TypeError, ValueError):
            continue
        records.append(
            ContactRecord(
                record_id,
                int(row.get("version") or 0),
                company_id,
                {key: row.get(key) for key in columns},
            )
        )
    return records


def index_companies(records: list[CompanyRecord]) -> tuple[dict[str, list[CompanyRecord]], dict[str, list[CompanyRecord]]]:
    by_piva: dict[str, list[CompanyRecord]] = collections.defaultdict(list)
    by_name: dict[str, list[CompanyRecord]] = collections.defaultdict(list)
    for record in records:
        if record.piva:
            by_piva[record.piva].append(record)
        if normalize_name(record.name):
            by_name[normalize_name(record.name)].append(record)
    return by_piva, by_name


def find_company(source: SourceCompany, by_piva: dict[str, list[CompanyRecord]], by_name: dict[str, list[CompanyRecord]]) -> tuple[CompanyRecord | None, str, str]:
    piva = normalize_piva(source.piva)
    if piva and len(by_piva.get(piva, [])) == 1:
        return by_piva[piva][0], "partitaIva", ""
    if piva and len(by_piva.get(piva, [])) > 1:
        return None, "ambigua", f"Partita IVA duplicata in AntiCrm: {piva}"
    name = normalize_name(source.name)
    candidates = by_name.get(name, []) if name else []
    if len(candidates) == 1:
        candidate = candidates[0]
        # Un match per nome non deve mai riusare un'azienda con una P.IVA
        # diversa da quella della cache.
        if piva and candidate.piva and candidate.piva != piva:
            return None, "conflitto", f"stessa ragione sociale ma Partita IVA diversa ({candidate.piva})"
        return candidate, "ragioneSociale", ""
    if len(candidates) > 1:
        return None, "ambigua", f"più aziende con la stessa ragione sociale: {source.name}"
    return None, "nuova", ""


def source_fields(source: SourceCompany) -> dict[str, str]:
    return {key: candidate.value for key, candidate in source.values.items() if candidate.value}


def source_origin(source: SourceCompany, field_name: str) -> str:
    candidate = source.values.get(field_name)
    return candidate.source if candidate else "; ".join(source.source_paths[:2])


def current_text(record: CompanyRecord | ContactRecord | None, field_name: str) -> str:
    if record is None:
        return ""
    return as_text(record.fields.get(field_name))


def add_company_difference(
    plan: CompanyPlan,
    field_name: str,
    current: Any,
    source_value: str,
    action: str,
) -> None:
    plan.differences.append(
        Difference(
            "Azienda",
            plan.source.piva,
            plan.source.name,
            plan.current.id if plan.current else None,
            plan.current.crm_key if plan.current else "",
            "",
            None,
            field_name,
            as_text(current),
            source_value,
            action,
            source_origin(plan.source, field_name),
        )
    )


def plan_company(source: SourceCompany, current: CompanyRecord | None, reason: str, writable: set[str]) -> CompanyPlan:
    if current is None and reason in {"ambigua", "conflitto"}:
        return CompanyPlan(source, None, reason, message="; ".join(x for x in [reason] if x))
    if current is None and not source.name:
        return CompanyPlan(source, None, "errore", message="Ragione sociale mancante")
    if current is None and not source.piva:
        # Sarà gestita con POST /api/aziende, perché l'import wizard richiede
        # una chiave per riconoscere le righe.
        plan = CompanyPlan(source, None, "nuova-senza-piva", reason)
    else:
        plan = CompanyPlan(source, current, "nuova" if current is None else "esistente", reason)

    values = source_fields(source)
    for field_name, value in values.items():
        if field_name not in writable and field_name != "partitaIva":
            plan.unsupported.append((field_name, value))
            add_company_difference(plan, field_name, "", value, "non importato: campo non disponibile/modificabile")
            continue
        old = current_text(current, field_name)
        if is_blank(old):
            plan.import_values[field_name] = value
            add_company_difference(
                plan,
                field_name,
                old,
                value,
                "da aggiungere" if current else "da aggiungere (nuova Azienda)",
            )
        elif compare_value(field_name, old) != compare_value(field_name, value):
            add_company_difference(plan, field_name, old, value, "non modificato: valore già presente in AntiCrm")
    if current is not None and reason != "partitaIva":
        plan.direct_values = dict(plan.import_values)
        plan.import_values = {}
    if current is None and plan.status == "nuova-senza-piva":
        plan.direct_values = dict(plan.import_values)
        plan.import_values = {}
    if current is None and not plan.import_values and plan.status == "nuova":
        # Una nuova riga deve comunque avere almeno la chiave; il campo nome è
        # obbligatorio e viene controllato prima di costruire il file.
        plan.import_values = {"partitaIva": source.piva, "ragioneSociale": source.name}
    return plan


def contact_identity_match(source: SourceContact, record: ContactRecord) -> bool:
    source_li = normalize_url(source.values.get("linkedIn"))
    source_email = normalize_email(source.values.get("email"))
    source_name = normalize_name(source.name())
    if source_li and source_li == record.linkedin:
        return True
    if source_email and source_email == record.email:
        return True
    return bool(source_name and source_name == normalize_name(record.full_name))


def find_contact(
    source: SourceContact,
    company_id: int | None,
    contacts_by_company: dict[int, list[ContactRecord]],
    by_email: dict[str, list[ContactRecord]],
    by_linkedin: dict[str, list[ContactRecord]],
) -> tuple[ContactRecord | None, str, str]:
    if company_id is None:
        return None, "nuovo", "azienda nuova"
    in_company = contacts_by_company.get(company_id, [])
    source_li = normalize_url(source.values.get("linkedIn"))
    source_email = normalize_email(source.values.get("email"))
    source_name = normalize_name(source.name())

    if source_li:
        strong = [c for c in in_company if c.linkedin == source_li]
        if len(strong) == 1:
            return strong[0], "linkedin", ""
        outside = [c for c in by_linkedin.get(source_li, []) if c.company_id != company_id]
        if outside:
            return None, "conflitto", "profilo LinkedIn già collegato a un'altra Azienda"
    if source_email:
        strong = [c for c in in_company if c.email == source_email]
        if len(strong) == 1:
            return strong[0], "email", ""
        outside = [c for c in by_email.get(source_email, []) if c.company_id != company_id]
        if outside:
            return None, "conflitto", "email già usata da un'altra Azienda"
    if source_name:
        named = [c for c in in_company if normalize_name(c.full_name) == source_name]
        if len(named) == 1:
            return named[0], "nome", ""
        if len(named) > 1:
            return None, "ambigua", "più Contatti con lo stesso nome nell'Azienda"
    return None, "nuovo", ""


def add_contact_difference(
    plan: ContactPlan,
    field_name: str,
    current: Any,
    source_value: str,
    action: str,
) -> None:
    plan.differences.append(
        Difference(
            "Contatto",
            plan.company.piva,
            plan.company.name,
            plan.company_record.id if plan.company_record else None,
            plan.company_record.crm_key if plan.company_record else "",
            plan.source.identity_label(),
            plan.current.id if plan.current else None,
            field_name,
            as_text(current),
            source_value,
            action,
            "; ".join(plan.source.source_paths[:2]),
        )
    )


def plan_contact(
    company: SourceCompany,
    source: SourceContact,
    company_record: CompanyRecord | None,
    current: ContactRecord | None,
    reason: str,
    writable: set[str],
) -> ContactPlan:
    status = "nuovo" if current is None else "esistente"
    if reason in {"conflitto", "ambigua"}:
        return ContactPlan(company, source, company_record, current, reason, message=reason)
    plan = ContactPlan(company, source, company_record, current, status, reason)
    source_values = dict(source.values)
    if current is not None:
        # Nome completo viene scomposto: così un cognome mancante si può
        # aggiungere senza sovrascrivere il nome già presente.
        first, last = split_name(source_values.get("nomeCompleto", ""))
        current_name = as_text(current.fields.get("nome"))
        current_last = as_text(current.fields.get("cognome"))
        if first and is_blank(current_name):
            plan.update_values["nome"] = first
            add_contact_difference(plan, "nome", current_name, first, "da aggiungere")
        elif first and not is_blank(current_name) and compare_value("nome", current_name) != compare_value("nome", first):
            add_contact_difference(plan, "nome", current_name, first, "non modificato: valore già presente in AntiCrm")
        if last and is_blank(current_last):
            plan.update_values["cognome"] = last
            add_contact_difference(plan, "cognome", current_last, last, "da aggiungere")
        elif last and not is_blank(current_last) and compare_value("cognome", current_last) != compare_value("cognome", last):
            add_contact_difference(plan, "cognome", current_last, last, "non modificato: valore già presente in AntiCrm")
        source_values.pop("nomeCompleto", None)
    else:
        if not source_values.get("nomeCompleto"):
            if source_values.get("email"):
                source_values["nomeCompleto"] = source_values["email"]
            else:
                plan.status = "errore"
                plan.message = "Nome del Contatto mancante"
                return plan

    for field_name, value in source_values.items():
        if not value or field_name in {"nome", "cognome"}:
            continue
        if field_name not in writable:
            # Per ora le cache non contengono custom Contatto; se in futuro ne
            # arrivassero, non scriviamo alla cieca.
            add_contact_difference(plan, field_name, "", value, "non importato: campo non disponibile/modificabile")
            continue
        old = current_text(current, field_name)
        if is_blank(old):
            plan.update_values[field_name] = value
            add_contact_difference(
                plan,
                field_name,
                old,
                value,
                "da aggiungere" if current else "da aggiungere (nuovo Contatto)",
            )
        elif compare_value(field_name, old) != compare_value(field_name, value):
            add_contact_difference(plan, field_name, old, value, "non modificato: valore già presente in AntiCrm")
    return plan


# ----------------------------- report -------------------------------------


def difference_label(difference: Difference) -> str:
    if difference.record_type == "Contatto" and difference.field == "note":
        return FIELD_LABELS["note_contatto"]
    return FIELD_LABELS.get(difference.field, difference.field)


def truncate_excel(value: Any) -> Any:
    text = as_text(value)
    return text[:32700] if len(text) > 32700 else value


def style_sheet(ws) -> None:
    if ws.max_row >= 1:
        for cell in ws[1]:
            cell.font = Font(bold=True, color="FFFFFF")
            cell.fill = PatternFill("solid", fgColor="1F4E78")
            cell.alignment = Alignment(vertical="top", wrap_text=True)
        ws.freeze_panes = "A2"
        ws.auto_filter.ref = ws.dimensions
    for column_cells in ws.columns:
        values = [len(as_text(c.value)) for c in column_cells[:1000] if c.value is not None]
        width = min(max(max(values, default=10) + 2, 12), 48)
        ws.column_dimensions[get_column_letter(column_cells[0].column)].width = width
    for row in ws.iter_rows(min_row=2):
        for cell in row:
            cell.alignment = Alignment(vertical="top", wrap_text=True)


def write_rows_sheet(wb: Workbook, title: str, headers: list[str], rows: Iterable[Iterable[Any]]) -> None:
    ws = wb.create_sheet(title)
    ws.append(headers)
    for row in rows:
        ws.append([truncate_excel(x) for x in row])
    style_sheet(ws)


def write_report(
    path: Path,
    *,
    source_dir: Path,
    entries: list[CacheEntry],
    companies: list[SourceCompany],
    company_plans: list[CompanyPlan],
    contact_plans: list[ContactPlan],
    errors: list[dict[str, Any]],
    apply_mode: bool,
    apply_results: dict[str, Any],
) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    wb = Workbook()
    summary = wb.active
    summary.title = "Riepilogo"
    summary.append(["Voce", "Valore"])
    counts = collections.Counter()
    counts.update(f"aziende_{p.status}" for p in company_plans)
    counts.update(f"contatti_{p.status}" for p in contact_plans)
    counts["differenze_totali"] = sum(len(p.differences) for p in company_plans) + sum(len(p.differences) for p in contact_plans)
    counts["aziende_con_valori_da_importare"] = sum(bool(p.import_values or p.direct_values) for p in company_plans)
    counts["contatti_con_valori_da_importare"] = sum(bool(p.update_values) and p.status in {"esistente", "nuovo"} for p in contact_plans)
    summary_rows = [
        ("Modalità", "APPLY" if apply_mode else "PREVIEW (nessuna scrittura)"),
        ("Sorgente", str(source_dir)),
        ("Cache JSON lette", len(entries)),
        ("Aziende aggregate", len(companies)),
        ("Generato il", datetime.now().astimezone().isoformat(timespec="seconds")),
    ]
    summary_rows.extend(sorted((key, value) for key, value in counts.items()))
    summary_rows.extend(sorted((f"esito_{key}", value) for key, value in apply_results.items()))
    for row in summary_rows:
        summary.append(row)
    style_sheet(summary)

    differences = []
    for plan in company_plans:
        differences.extend(plan.differences)
    for plan in contact_plans:
        differences.extend(plan.differences)
    diff_headers = [
        "Entità",
        "Partita IVA",
        "Azienda",
        "ID Azienda AntiCrm",
        "Chiave CRM",
        "Contatto",
        "ID Contatto AntiCrm",
        "Campo",
        "Valore AntiCrm",
        "Valore cache",
        "Azione",
        "Origine cache",
    ]
    write_rows_sheet(
        wb,
        "Differenze",
        diff_headers,
        (
            [
                d.record_type,
                d.piva,
                d.company_name,
                d.company_id,
                d.crm_key,
                d.contact_name,
                d.contact_id,
                difference_label(d),
                d.current,
                d.source,
                d.action,
                d.origin,
            ]
            for d in differences
        ),
    )

    company_headers = [
        "Stato",
        "Partita IVA",
        "Azienda cache",
        "ID AntiCrm",
        "Chiave CRM",
        "Match",
        "Campi da aggiungere",
        "Campi diversi non sovrascritti",
        "Messaggio",
        "Applicazione",
        "Sorgenti",
    ]
    write_rows_sheet(
        wb,
        "Aziende",
        company_headers,
        (
            [
                p.status,
                p.source.piva,
                p.source.name,
                p.current.id if p.current else "",
                p.current.crm_key if p.current else "",
                p.match_reason,
                len(p.import_values) + len(p.direct_values),
                sum(1 for d in p.differences if "non modificato" in d.action),
                p.message,
                p.applied,
                "; ".join(p.source.source_paths),
            ]
            for p in company_plans
        ),
    )

    contact_headers = [
        "Stato",
        "Partita IVA",
        "Azienda",
        "ID Azienda AntiCrm",
        "Contatto cache",
        "Email cache",
        "LinkedIn cache",
        "ID Contatto AntiCrm",
        "Match",
        "Campi da aggiungere",
        "Campi diversi non sovrascritti",
        "Messaggio",
        "Applicazione",
        "Sorgenti",
    ]
    write_rows_sheet(
        wb,
        "Contatti",
        contact_headers,
        (
            [
                p.status,
                p.company.piva,
                p.company.name,
                p.company_record.id if p.company_record else "",
                p.source.identity_label(),
                p.source.values.get("email", ""),
                p.source.values.get("linkedIn", ""),
                p.current.id if p.current else "",
                p.match_reason,
                len(p.update_values),
                sum(1 for d in p.differences if "non modificato" in d.action),
                p.message,
                p.applied,
                "; ".join(p.source.source_paths),
            ]
            for p in contact_plans
        ),
    )

    conflict_rows = []
    for company in companies:
        for field_name, chosen, alternative, origin in company.alternatives:
            conflict_rows.append(["Azienda", company.piva, company.name, "", FIELD_LABELS.get(field_name, field_name), chosen, alternative, origin])
        for contact in company.contacts:
            for field_name, chosen, alternative in contact.alternatives:
                conflict_rows.append([
                "Contatto",
                company.piva,
                company.name,
                contact.identity_label(),
                FIELD_LABELS["note_contatto"] if field_name == "note" else FIELD_LABELS.get(field_name, field_name),
                chosen,
                alternative,
                "; ".join(contact.source_paths),
            ])
    write_rows_sheet(
        wb,
        "Conflitti fonte",
        ["Entità", "Partita IVA", "Azienda", "Contatto", "Campo", "Valore scelto", "Alternativa", "Origine"],
        conflict_rows,
    )

    write_rows_sheet(
        wb,
        "Errori",
        ["Tipo", "Chiave", "Messaggio", "Dettaglio"],
        ([e.get("tipo", ""), e.get("chiave", ""), e.get("messaggio", ""), e.get("dettaglio", "")] for e in errors),
    )
    wb.save(path)


# ----------------------------- orchestration -------------------------------


def desired_company_columns(catalog: set[str]) -> list[str]:
    keys = ["crmKey", "partitaIva", "ragioneSociale", *sorted(COMPANY_CORE_KEYS - {"partitaIva", "ragioneSociale"})]
    keys += sorted(k for k in IMPORTABLE_COMPANY_KEYS if k.startswith("custom.") or k.startswith("chiave."))
    return [k for k in dict.fromkeys(keys) if k in catalog or k in {"partitaIva", "ragioneSociale"}]


def desired_contact_columns(catalog: set[str]) -> list[str]:
    keys = [
        "nomeCompleto",
        "nome",
        "cognome",
        "ruolo",
        "email",
        "tipoEmail",
        "telefono",
        "linkedIn",
        "note",
        "azienda.partitaIva",
        "azienda.crmKey",
        "azienda.ragioneSociale",
    ]
    return [k for k in keys if k in catalog or k.startswith("azienda.")]


def contact_writable_keys(catalog: set[str]) -> set[str]:
    # nomeCompleto è leggibile e scrivibile nell'endpoint, anche se il catalogo
    # può esporre separatamente nome/cognome.
    return {k for k in CONTACT_CORE_KEYS if k in catalog or k == "nomeCompleto"}


def company_writable_keys(catalog: set[str]) -> set[str]:
    return {k for k in IMPORTABLE_COMPANY_KEYS if k in catalog or k in {"partitaIva", "ragioneSociale"}}


def build_plans(
    sources: list[SourceCompany],
    companies: list[CompanyRecord],
    contacts: list[ContactRecord],
    company_writable: set[str],
    contact_writable: set[str],
    *,
    target_only: bool,
    existing_only: bool = False,
    new_only: bool = False,
    new_only_keys: set[str] | None = None,
) -> tuple[list[CompanyPlan], list[ContactPlan]]:
    by_piva, by_name = index_companies(companies)
    contacts_by_company: dict[int, list[ContactRecord]] = collections.defaultdict(list)
    by_email: dict[str, list[ContactRecord]] = collections.defaultdict(list)
    by_linkedin: dict[str, list[ContactRecord]] = collections.defaultdict(list)
    for contact in contacts:
        contacts_by_company[contact.company_id].append(contact)
        if contact.email:
            by_email[contact.email].append(contact)
        if contact.linkedin:
            by_linkedin[contact.linkedin].append(contact)

    company_plans: list[CompanyPlan] = []
    contact_plans: list[ContactPlan] = []
    for source in sources:
        current, reason, message = find_company(source, by_piva, by_name)
        if existing_only and current is None and reason == "nuova":
            company_plans.append(
                CompanyPlan(
                    source,
                    None,
                    "ignorata",
                    reason,
                    message="Azienda nuova ignorata (--existing-only)",
                )
            )
            continue
        if new_only and source.key not in (new_only_keys or set()):
            if reason in {"ambigua", "conflitto"}:
                plan = plan_company(source, current, reason, company_writable)
                if message:
                    plan.message = message
                company_plans.append(plan)
            else:
                company_plans.append(
                    CompanyPlan(
                        source,
                        current,
                        "ignorata",
                        reason,
                        message="Azienda esistente ignorata (--new-only)",
                    )
                )
            continue
        if source.piva and not is_acceptable_piva(source.piva):
            plan = CompanyPlan(
                source,
                current,
                "errore",
                reason,
                message=f"Partita IVA non valida per AntiCrm: {source.piva}",
            )
            add_company_difference(plan, "partitaIva", current_text(current, "partitaIva"), source.piva, "non importato: Partita IVA non valida")
            company_plans.append(plan)
            continue
        plan = plan_company(source, current, reason, company_writable)
        if message:
            plan.message = message
        company_plans.append(plan)
        if plan.status in {"ambigua", "conflitto", "errore", "ignorata"}:
            continue
        if target_only:
            selected = [c for c in source.contacts if c.target]
        else:
            selected = source.contacts
        for contact in selected:
            current_contact, contact_reason, contact_message = find_contact(
                contact,
                current.id if current else None,
                contacts_by_company,
                by_email,
                by_linkedin,
            )
            cp = plan_contact(source, contact, current, current_contact, contact_reason, contact_writable)
            if contact_message:
                cp.message = contact_message
                cp.status = "conflitto"
            contact_plans.append(cp)
    return company_plans, contact_plans


def refresh_state(client: AntiCrmClient, company_catalog: list[dict[str, Any]], contact_catalog: list[dict[str, Any]]) -> tuple[list[CompanyRecord], list[ContactRecord]]:
    company_catalog_keys = catalog_keys(company_catalog)
    contact_catalog_keys = catalog_keys(contact_catalog)
    company_columns = desired_company_columns(company_catalog_keys)
    contact_columns = desired_contact_columns(contact_catalog_keys)
    company_rows = client.query_all("/api/aziende/query", company_columns)
    contact_rows = client.query_all("/api/contatti/query", contact_columns)
    return build_company_records(company_rows, company_columns), build_contact_records(contact_rows, contact_columns)


def apply_direct_companies(client: AntiCrmClient, plans: list[CompanyPlan], errors: list[dict[str, Any]]) -> None:
    for plan in plans:
        values = dict(plan.direct_values)
        if not values:
            continue
        try:
            if plan.current is None:
                result = client.create_company(api_fields(values))
                plan.applied = "creata via API"
                # L'ID verrà riletta per i Contatti; teniamo comunque traccia.
                plan.message = (plan.message + "; " if plan.message else "") + f"creata {result.get('crmKey', '')}".strip()
            else:
                result = client.update_company(plan.current, api_fields(values))
                plan.applied = "campi vuoti aggiornati via API"
                plan.current.version = int(result.get("version") or plan.current.version + 1)
        except Exception as exc:
            plan.applied = "errore"
            errors.append({"tipo": "Azienda", "chiave": plan.source.piva or plan.source.name, "messaggio": str(exc), "dettaglio": "scrittura diretta"})


def api_fields(values: dict[str, str]) -> dict[str, str]:
    # Il writer API vuole le chiavi senza il prefisso azienda.*.
    return {key: value for key, value in values.items()}


def apply_contact_plans(
    client: AntiCrmClient,
    contact_plans: list[ContactPlan],
    errors: list[dict[str, Any]],
) -> None:
    """Applica piani già ricalcolati sullo stato post-import.

    I piani di contatto devono essere costruiti dopo l'import Aziende: così una
    nuova Azienda ha già il suo ID e un rerun non crea duplicati.
    """
    for index, plan in enumerate(contact_plans, 1):
        if index == 1 or index % 100 == 0:
            print(f"Contatti: {index}/{len(contact_plans)}", file=sys.stderr)
        if plan.status not in {"esistente", "nuovo"}:
            plan.applied = "saltato"
            continue
        company = plan.company_record
        if company is None:
            plan.applied = "saltato"
            errors.append({"tipo": "Contatto", "chiave": plan.company.piva, "messaggio": "Azienda non trovata dopo l'import", "dettaglio": plan.source.identity_label()})
            continue
        try:
            if plan.current is not None:
                if not plan.update_values:
                    plan.applied = "invariato"
                    continue
                result = client.update_contact(plan.current, plan.update_values)
                plan.current.version = int(result.get("version") or plan.current.version + 1)
                plan.applied = "campi vuoti aggiornati"
            else:
                values = dict(plan.source.values)
                values.setdefault("nomeCompleto", plan.source.values.get("email", ""))
                if not values.get("nomeCompleto"):
                    plan.applied = "saltato"
                    plan.message = "Nome mancante"
                    continue
                # Un Contatto nuovo non deve ricevere il vecchio contatto
                # principale: il server decide il principale solo se è il primo.
                result = client.create_contact(company.id, values)
                plan.applied = "creato"
                try:
                    plan.current = contact_from_detail(result, company.id)
                except Exception:
                    pass
        except Exception as exc:
            plan.applied = "errore"
            errors.append({"tipo": "Contatto", "chiave": plan.company.piva, "messaggio": str(exc), "dettaglio": plan.source.identity_label()})


def contact_from_detail(detail: dict[str, Any], company_id: int) -> ContactRecord:
    fields = dict(detail.get("campi") or {})
    fields["nomeCompleto"] = " ".join(x for x in [as_text(fields.get("nome")), as_text(fields.get("cognome"))] if x)
    return ContactRecord(int(detail["id"]), int(detail.get("version") or 0), company_id, fields)


def create_arg_parser() -> argparse.ArgumentParser:
    here = Path(__file__).resolve()
    default_source = here.parents[2] / "lead-list-enrichment"
    parser = argparse.ArgumentParser(description="Importa cache di enrich.py in AntiCrm senza sovrascrivere valori presenti.")
    parser.add_argument("--source-dir", type=Path, default=default_source, help="Cartella del progetto di arricchimento originale (default: sibling lead-list-enrichment)")
    parser.add_argument("--url", default=None, help="URL AntiCrm; default ANTICRM_URL o http://localhost:5080")
    parser.add_argument("--email", default=None, help="Utente Admin; default ANTICRM_EMAIL")
    parser.add_argument("--password", default=None, help="Password; preferire ANTICRM_PASSWORD o prompt interattivo")
    parser.add_argument("--report", type=Path, default=None, help="XLSX di output (default: out/anticrm-enrichment-<timestamp>.xlsx)")
    parser.add_argument("--apply", action="store_true", help="Applica le aggiunte dopo aver analizzato la preview")
    parser.add_argument("--target-only", action="store_true", help="Importa solo il referente target, non tutta la lista people")
    modes = parser.add_mutually_exclusive_group()
    modes.add_argument("--existing-only", action="store_true", help="Aggiorna solo Aziende già presenti; ignora le Aziende nuove e i loro Contatti")
    modes.add_argument("--new-only", action="store_true", help="Aggiunge solo Aziende senza corrispondenza per Partita IVA; ignora le Aziende già presenti")
    parser.add_argument("--include-unverified-site", action="store_true", help="Non usare il filtro di sicurezza sui siti non verificati (non consigliato)")
    parser.add_argument("--continue-on-import-errors", action="store_true", help="Applica anche le righe valide se l'anteprima import contiene errori")
    parser.add_argument("--piva", action="append", default=[], help="Limita a una o più Partite IVA (ripetibile)")
    parser.add_argument("--max-companies", type=int, default=0, help="Limita il numero di aziende dopo l'aggregazione (test)")
    parser.add_argument("--max-contacts", type=int, default=0, help="Limita il numero di contatti pianificati (test/ripresa a blocchi)")
    parser.add_argument("--contact-offset", type=int, default=0, help="Salta i primi N contatti pianificati (ripresa a blocchi)")
    parser.add_argument("--timeout", type=float, default=90.0)
    return parser


def default_report_path() -> Path:
    stamp = datetime.now().strftime("%Y%m%d-%H%M%S")
    return Path("out") / f"anticrm-enrichment-{stamp}.xlsx"


def select_sources(sources: list[SourceCompany], args: argparse.Namespace) -> list[SourceCompany]:
    if args.piva:
        wanted = {canonical_piva(x) for x in args.piva}
        sources = [s for s in sources if canonical_piva(s.piva) in wanted or s.key in wanted]
    sources = [s for s in sources if s.name or s.piva]
    if args.max_companies:
        sources = sources[: args.max_companies]
    return sources


def select_contact_slice(plans: list[ContactPlan], args: argparse.Namespace) -> list[ContactPlan]:
    start = max(args.contact_offset, 0)
    end = start + args.max_contacts if args.max_contacts else None
    return plans[start:end]


def prepare_client(args: argparse.Namespace) -> tuple[AntiCrmClient, dict[str, Any]]:
    url = args.url or os.environ.get("ANTICRM_URL", "http://localhost:5080")
    email = args.email or os.environ.get("ANTICRM_EMAIL") or os.environ.get("ADMIN_EMAIL", "")
    password = args.password or os.environ.get("ANTICRM_PASSWORD") or os.environ.get("ADMIN_PASSWORD", "")
    if not email:
        raise RuntimeError("Imposta ANTICRM_EMAIL o usa --email")
    if not password:
        password = getpass.getpass("Password AntiCrm: ")
    client = AntiCrmClient(url, timeout=args.timeout)
    me = client.login(email, password)
    return client, me


def main(argv: list[str] | None = None) -> int:
    args = create_arg_parser().parse_args(argv)
    source_dir = args.source_dir.expanduser().resolve()
    report_path = (args.report or default_report_path()).expanduser().resolve()
    errors: list[dict[str, Any]] = []
    client: AntiCrmClient | None = None
    apply_results: dict[str, Any] = {}
    try:
        if not source_dir.is_dir():
            raise RuntimeError(f"Cartella sorgente inesistente: {source_dir}")
        entries = load_cache_entries(source_dir)
        sources = select_sources(
            merge_source_entries(entries, include_unverified=args.include_unverified_site),
            args,
        )
        if not sources:
            raise RuntimeError("Nessuna azienda cache selezionata")

        client, me = prepare_client(args)
        print(f"Connesso ad AntiCrm come {me.get('nome') or me.get('email')}", file=sys.stderr)
        company_catalog = client.catalog("Azienda")
        contact_catalog = client.catalog("Contatto")
        company_catalog_keys = catalog_keys(company_catalog)
        contact_catalog_keys = catalog_keys(contact_catalog)
        company_writable = company_writable_keys(company_catalog_keys)
        contact_writable = contact_writable_keys(contact_catalog_keys)
        companies, contacts = refresh_state(client, company_catalog, contact_catalog)
        print(f"Cache: {len(sources)} aziende; AntiCrm: {len(companies)} aziende, {len(contacts)} contatti", file=sys.stderr)
        new_only_keys: set[str] | None = None
        if args.new_only:
            by_piva, by_name = index_companies(companies)
            new_only_keys = {
                source.key
                for source in sources
                if source.piva and find_company(source, by_piva, by_name)[1] == "nuova"
            }

        company_plans, contact_plans = build_plans(
            sources,
            companies,
            contacts,
            company_writable,
            contact_writable,
            target_only=args.target_only,
            existing_only=args.existing_only,
            new_only=args.new_only,
            new_only_keys=new_only_keys,
        )
        contact_plans = select_contact_slice(contact_plans, args)

        # Il report viene scritto prima dell'apply: se una sessione lunga si
        # interrompe, resta comunque una fotografia completa del piano.
        write_report(
            report_path,
            source_dir=source_dir,
            entries=entries,
            companies=sources,
            company_plans=company_plans,
            contact_plans=contact_plans,
            errors=errors,
            apply_mode=args.apply,
            apply_results=apply_results,
        )
        print(f"Report preview: {report_path}", file=sys.stderr)

        if not args.apply:
            print("Preview completata: nessun dato è stato scritto in AntiCrm.", file=sys.stderr)
            return 0

        # Ricontrolliamo subito prima di scrivere: se qualcuno ha valorizzato
        # un campo durante la preview, il nuovo piano non lo sovrascrive.
        companies, contacts = refresh_state(client, company_catalog, contact_catalog)
        company_plans, contact_plans = build_plans(
            sources,
            companies,
            contacts,
            company_writable,
            contact_writable,
            target_only=args.target_only,
            existing_only=args.existing_only,
            new_only=args.new_only,
            new_only_keys=new_only_keys,
        )
        contact_plans = select_contact_slice(contact_plans, args)
        write_report(
            report_path,
            source_dir=source_dir,
            entries=entries,
            companies=sources,
            company_plans=company_plans,
            contact_plans=contact_plans,
            errors=errors,
            apply_mode=True,
            apply_results={"ricontrollo_pre_apply": "ok"},
        )

        # Le aziende riconosciute solo per nome non possono stare nello stesso
        # lotto con chiave Partita IVA; vengono gestite con PUT/POST, sempre
        # con campi già filtrati sui soli vuoti.
        apply_direct_companies(client, company_plans, errors)
        apply_results["aziende_api_dirette"] = sum(1 for p in company_plans if p.applied and "errore" not in p.applied)

        # Il lotto usa solo le righe riconosciute/creabili per Partita IVA.
        importable = [p for p in company_plans if p.import_values and normalize_piva(p.source.piva)]
        if importable:
            lotto = client.import_rows(importable, company_writable, continue_on_errors=args.continue_on_import_errors)
            apply_results["lotto_aziende"] = lotto.get("id") if lotto else ""
            apply_results["aziende_nel_lotto"] = len(importable)
            if lotto:
                for plan in importable:
                    plan.applied = "import lotto AntiCrm applicato"
        else:
            apply_results["aziende_nel_lotto"] = 0

        # Rileggiamo dopo il lotto: le nuove Aziende hanno ora ID e Version, e
        # il piano contatti resta idempotente se lo script viene rilanciato.
        companies_after, contacts_after = refresh_state(client, company_catalog, contact_catalog)
        # Ricostruisce i piani Contatto sullo stato reale post-import, non sui
        # dati della preview (che potevano descrivere Aziende nuove).
        _, refreshed_contact_plans = build_plans(
            sources,
            companies_after,
            contacts_after,
            company_writable,
            contact_writable,
            target_only=args.target_only,
            existing_only=args.existing_only,
            new_only=args.new_only,
            new_only_keys=new_only_keys,
        )
        refreshed_contact_plans = select_contact_slice(refreshed_contact_plans, args)
        apply_contact_plans(client, refreshed_contact_plans, errors)
        contact_plans = refreshed_contact_plans
        apply_results["contatti_processati"] = len(contact_plans)
        apply_results["contatti_scritti"] = sum(1 for p in contact_plans if p.applied in {"creato", "campi vuoti aggiornati"})
        apply_results["errori"] = len(errors)

        write_report(
            report_path,
            source_dir=source_dir,
            entries=entries,
            companies=sources,
            company_plans=company_plans,
            contact_plans=contact_plans,
            errors=errors,
            apply_mode=True,
            apply_results=apply_results,
        )
        print(f"Import completato. Report finale: {report_path}", file=sys.stderr)
        return 0 if not errors else 1
    except Exception as exc:
        errors.append({"tipo": "Esecuzione", "chiave": "", "messaggio": str(exc), "dettaglio": ""})
        print(f"errore: {exc}", file=sys.stderr)
        # Se possibile non perdiamo il report già prodotto.
        return 1
    finally:
        if client is not None:
            client.logout()


if __name__ == "__main__":
    raise SystemExit(main())
