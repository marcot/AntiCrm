"""Costanti e connessioni condivise dal benchmark SQLite / PostgreSQL / DuckDB di AntiCrm."""
import os
import sqlite3
from pathlib import Path

# Cartella di lavoro (copie del DB, file generati). Mai dentro il repo: contiene dati reali.
WORK = Path(os.environ.get("BENCH_DIR", "/tmp/anticrm-bench"))
REAL_DB = Path(os.environ.get("BENCH_REAL_DB", str(WORK / "real.db")))
PG_DSN = os.environ.get("BENCH_PG_DSN", "dbname=anticrm_bench options='-c timezone=UTC'")
PG_ADMIN_DSN = os.environ.get("BENCH_PG_ADMIN_DSN", "dbname=postgres")
STRIDE = 10_000_000  # offset degli Id per ogni replica del dataset


def sqlite_path(scale: int) -> Path:
    return WORK / f"bench_x{scale}.db"


def duck_path(scale: int) -> Path:
    return WORK / f"bench_x{scale}.duckdb"


def pg_dbname(scale: int) -> str:
    return f"anticrm_bench_x{scale}"


def pg_dsn(scale: int) -> str:
    return PG_DSN.replace("anticrm_bench", pg_dbname(scale))


def sqlite_connect(path: Path, readonly: bool = False) -> sqlite3.Connection:
    """Connessione con gli stessi PRAGMA dell'app (SqlitePragmas.cs + WAL + FK + busy timeout 30 s)."""
    uri = f"file:{path}?mode={'ro' if readonly else 'rwc'}"
    con = sqlite3.connect(uri, uri=True, timeout=30, isolation_level=None, check_same_thread=False)
    con.execute("PRAGMA journal_mode=WAL")
    con.execute("PRAGMA synchronous=NORMAL")
    con.execute("PRAGMA cache_size=-16384")
    con.execute("PRAGMA mmap_size=268435456")
    con.execute("PRAGMA foreign_keys=ON")
    return con


# Espressioni del testo indicizzato, identiche a quelle dei trigger reali (Data/Fts.cs).
AZ_TESTO = """coalesce(a.CrmKey,'') || ' ' || coalesce(a.PartitaIva,'') || ' ' || a.RagioneSociale || ' ' ||
coalesce(a.Citta,'') || ' ' || coalesce(a.Provincia,'') || ' ' || coalesce(a.Sito,'') || ' ' ||
coalesce(a.Telefono,'') || ' ' || coalesce(a.Note,'') || ' ' ||
coalesce((SELECT group_concat(j.value, ' ') FROM json_each(a.CustomFields) j WHERE j.type = 'text'), '') || ' ' ||
coalesce((SELECT group_concat(coalesce(c.Nome,'') || ' ' || coalesce(c.Cognome,'') || ' ' || coalesce(c.Email,'') || ' ' ||
    coalesce(c.Ruolo,''), ' ') FROM Contatti c WHERE c.AziendaId = a.Id), '')"""

CT_TESTO = """coalesce(c.CrmKey,'') || ' ' || c.Nome || ' ' || coalesce(c.Cognome,'') || ' ' || coalesce(c.Email,'') || ' ' ||
coalesce(c.Ruolo,'') || ' ' || coalesce(c.Telefono,'') || ' ' || coalesce(c.Note,'') || ' ' ||
coalesce(c.LinkedInHeadline,'') || ' ' || coalesce(c.AziendaAttualeDichiarata,'') || ' ' ||
coalesce((SELECT group_concat(j.value, ' ') FROM json_each(c.CustomFields) j WHERE j.type = 'text'), '') || ' ' ||
coalesce((SELECT a.RagioneSociale || ' ' || coalesce(a.PartitaIva,'') || ' ' || a.CrmKey FROM Aziende a WHERE a.Id = c.AziendaId), '')"""
