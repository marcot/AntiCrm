"""Genera i golden della verifica email dai sorgenti Python di riferimento.

Uso:  python3 tools/parity/dump_golden_email.py ../verify-email ../lead-list-enrichment
Scrive tests/AntiCrm.Enrichment.Tests/golden/email.json. I test C# confrontano il porting con questo file:
non serve Python per eseguirli.
"""
import ast
import importlib.util
import itertools
import json
import subprocess
import sys
from pathlib import Path

ve_dir = Path(sys.argv[1]).resolve()
en_dir = Path(sys.argv[2]).resolve()
sys.path.insert(0, str(ve_dir))

spec = importlib.util.spec_from_file_location("verify_email", ve_dir / "verify_email.py")
ve = importlib.util.module_from_spec(spec)
sys.modules["verify_email"] = ve
spec.loader.exec_module(ve)
import disposable_domains as dd

# enrich.py non si importa (dipende da curl_cffi): si estraggono solo le funzioni pure che servono.
src = (en_dir / "enrich.py").read_text()
tree = ast.parse(src)
wanted = {"_normalize_name", "_generate_email_variants"}
ns = {}
code = "import unicodedata\n" + "\n".join(ast.get_source_segment(src, n) for n in tree.body
                                         if isinstance(n, ast.FunctionDef) and n.name in wanted)
exec(code, ns)
cap = next(n for n in tree.body if isinstance(n, ast.Assign) and getattr(n.targets[0], "id", "") == "CATCHALL_CONFIDENCE_CAP")


def commit(d):
    try:
        return subprocess.check_output(["git", "-C", str(d), "rev-parse", "--short", "HEAD"], text=True).strip()
    except Exception:
        return "?"


nomi = [("Enrico", "Agostini"), ("Eugenio", "D'Ursi"), ("Niccolò", "Bertè"), ("Anna Maria", "Rossi-Bianchi"),
        ("Ugo", ""), ("", "Gallini"), ("Alberto", "De Gaspari"), ("ÉLODIE", "Ç'Ña"), ("", "")]
domini = ["acme.it", "contoso-microsoft.com", "google-workspace.io", "example.com"]

out = {
    "sorgenti": {"verify_email": commit(ve_dir), "enrich": commit(en_dir)},
    "catchall_confidence_cap": ast.literal_eval(cap.value),
    "normalize_name": {f"{a}|{b}": ve._normalize_name(a + b) for a, b in nomi},
    "variants": [
        {"fn": fn, "ln": ln, "domain": d, "patterns": p, "result": ve._generate_email_variants(fn, ln, d, patterns=p)}
        for (fn, ln) in nomi for d in domini for p in [None, ve._get_domain_guess_patterns(d)]
    ],
    "candidates": [{"fn": fn, "ln": ln, "result": ns["_generate_email_variants"](fn, ln, "acme.it")} for fn, ln in nomi],
    "domain_patterns": {d: ve._get_domain_guess_patterns(d) for d in domini},
    "role": {e: list(ve.is_role_account(e)) for e in
             ["info@x.it", "INFO@x.it", "no-reply@x.it", "mario.rossi@x.it", "hr@x.it", "support@x.it", "infos@x.it"]},
    "classify": {r: ve._classify_smtp_response(r) for r in [
        "250 2.1.5 OK", "550 5.1.1 User unknown", "550 5.4.1 Recipient address rejected: Access denied",
        "554 5.7.1 Service unavailable; Client host blocked using Spamhaus", "452 4.2.2 Mailbox full",
        "421 4.4.2 Timeout — server non ha risposto", "550 Requested action not taken: mailbox unavailable",
        "550 5.2.1 The email account that you tried to reach is disabled", "550 No such user here",
        "553 sorry, that domain isn't in my list of allowed rcpthosts", "550 Access denied", "timed out", "",
        "550 Invalid recipient", "552 Mailbox full", "550 5.1.10 RESOLVER.ADR.RecipientNotFound", "500 strange",
    ]},
    "helo": {r: vars(ve._parse_helo_extensions(r.encode())) for r in [
        "250-mx.acme.it Hello\r\n250-SIZE 35882577\r\n250-8BITMIME\r\n250-STARTTLS\r\n250-ENHANCEDSTATUSCODES\r\n250-DSN\r\n250 CHUNKING\r\n",
        "250-mx.contoso.com\r\n250-AUTH LOGIN PLAIN\r\n250-BDAT\r\n250 SIZE\r\n",
        "250 OK\r\n",
        "250-host\r\n250\r\n250 PIPELINING\r\n",
    ]},
    "names_display": {d: list(ve._extract_names_from_display(d)) for d in
                      ["Marco Rossi", "Rossi, Marco", "Anna Maria De Luca", "Ugo", "  ", "Eugenio D'Ursi"]},
    "names_email": {e: list(ve._extract_names_from_email(e)) for e in
                    ["enrico.agostini@x.it", "m.rossi@x.it", "mario_rossi@x.it", "a-b-c@x.it", "info@x.it", "a..b@x.it", "x.@x.it"]},
    "disposable": {d: dd.is_disposable_domain(d) for d in
                   ["yopmail.com", "acme.it", "mailinator.com", "foo.tk", "startup.tech", "10minutemail.com", "tempmail.dev",
                    "insoftosra.it", "gmail.com", "x.store", "throwaway.email", "trashmail.ws"]},
    "disposable_count": len(dd._STATIC_DOMAINS),
}

# Confidenza e warning su un prodotto di combinazioni di EmailResult
conf = []
tls_opts = [None, ve.TLSCertInfo(cn="*.mx.it", is_wildcard=True), ve.TLSCertInfo(cn="mx", is_self_signed=True)]
helo_opts = [None, ve.HELOAnalysis(has_dsn=True), ve.HELOAnalysis(has_auth=True), ve.HELOAnalysis(has_bdat=True, has_dsn=True)]
classes = ["accepted", "mailbox_not_found", "client_blocked", "temporary", "exists_but_disabled", "unknown"]
for vf, dv, cls, mx, ti, hi, disp, free, role, ca, guessed in itertools.product(
        [True, False], [True, False], classes, [True, False], range(3), range(4), [False, True], [False, True], [False, True],
        [False, True], [False, True]):
    if not vf and dv:
        continue
    r = ve.EmailResult(email="x@acme.it", display="x@acme.it", valid_format=vf, domain_valid=dv,
                       mx_records=["mx.acme.it"] if mx else [], smtp_check=cls == "accepted", smtp_class=cls,
                       tls_info=tls_opts[ti], helo_info=helo_opts[hi], is_disposable=disp, is_free=free,
                       is_role=role, role_label="info" if role else "", is_catchall=ca,
                       guessed_email="g@acme.it" if guessed else None)
    conf.append({"vf": vf, "dv": dv, "cls": cls, "mx": mx, "tls": ti, "helo": hi, "disp": disp, "free": free, "role": role,
                 "ca": ca, "guessed": guessed, "confidence": ve._compute_confidence(r), "warnings": ve._build_warnings(r)})
out["confidence"] = conf

dest = Path(__file__).resolve().parents[2] / "tests/AntiCrm.Enrichment.Tests/golden/email.json"
dest.write_text(json.dumps(out, ensure_ascii=False, indent=1))
print(f"{dest}: {len(conf)} casi di confidenza, sorgenti {out['sorgenti']}")
