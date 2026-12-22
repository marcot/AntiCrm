"""Golden di LinkedIn e del sito aziendale da enrich.py.

Uso (con il venv del progetto originale, che ha tldextract):
  ../lead-list-enrichment/.venv/bin/python tools/parity/dump_golden_linkedin.py ../lead-list-enrichment
"""
import dataclasses
import json
import subprocess
import sys
from pathlib import Path

en = Path(sys.argv[1]).resolve()
sys.path.insert(0, str(en))
import enrich as e  # noqa: E402

fx = Path(__file__).resolve().parents[2] / "tests/AntiCrm.Enrichment.Tests/fixtures"
company = (fx / "company.html").read_text()
profile = (fx / "profile.html").read_text()
people_json = json.loads((fx / "people_search.json").read_text())


def cand(c):
    return None if c is None else {k: v for k, v in dataclasses.asdict(c).items()}


def person(p):
    return {"name": p.name, "role": p.role, "linkedin_url": p.linkedin_url}


names = ["INSOFT OSRA S.R.L.", "18Months S.r.l.", "5G SOCIETA' A RESPONSABILITA' LIMITATA", "@CULT S.R.L.",
         "01 INFORMATICA S.R.L.", "Società Benefit (in liquidazione) S.p.A.", "M.C.G. Management Consultance Group S.r.l.",
         "ACME Informatica S.p.A.", "Thron S.p.A.", "Gruppo Insoft \\ Sispac", "Ç'est Ñice GmbH & Co. KG", ""]
pairs = [("insoft osra", "insoft osra"), ("informatica", "qs informatica"), ("acme", "acme informatica"),
         ("thron", "thron spa"), ("datalab", "data lab"), ("abc", "xyz"), ("maritime ventures company builder", "maritime ventures"),
         ("a" * 250, "a" * 240 + "b" * 10)]
domains = ["https://www.insoftosra.it/contatti/", "www.18months.it", "info@atcult.it", "acme.co.uk", "http://sub.example.com:8080/x",
           "ACME S.P.A.", "", "localhost", "192.168.1.1", "https://it.linkedin.com/company/thron"]
queries = ["https://www.thron.com", "https://www.linkedin.com/company/thron/", "THRON S.p.A.", "data-services.it", "Insoft Osra S.r.l."]

score_cases = []
for (cname, website, rank) in [("THRON", "https://www.thron.com", 0), ("Thron Inc", "thron.io", 1), ("Throne Studio", "", 0),
                               ("Insoft Osra", "insoftosra.it", 2), ("Data Services", "dataservices.fr", 0), ("", "", 0)]:
    for (q, mode, hint) in [("https://www.thron.com", "domain", ""), ("THRON S.p.A.", "name", ""),
                            ("dataservices.it", "domain", "Data Services S.r.l."), ("insoftosra.it", "domain", "INSOFT OSRA S.R.L.")]:
        c = e.Candidate(universal_name="x", name=cname, website=website, rank=rank)
        e.score_candidate(c, q, mode, expected_name=hint)
        score_cases.append({"name": cname, "website": website, "rank": rank, "query": q, "mode": mode, "hint": hint,
                            "confidence": c.confidence, "reasons": c.reasons})

search_html = ('<a href="https://www.linkedin.com/company/thron/" class="x">THRON</a>'
               '<a href="https://it.linkedin.com/company/thron-inc">Thron &amp; Co</a>'
               '<a href="https://www.linkedin.com/company/thron/">THRON again</a>'
               '<a href="https://www.linkedin.com/company/abc/">{bad}</a>')
people_page = ('<ul><li data-test-id="employees-at"><a href="https://it.linkedin.com/in/mario-rossi?trk=x">'
               '<h3>Mario Rossi</h3><span>· 2nd</span><span>He/Him</span><p>Head of Partnerships at ACME</p></a></li>'
               '<li class="x"><a href="https://www.linkedin.com/in/anna-b/"><h3> Anna  Bianchi </h3><span>500+ connections</span>'
               '<span>Connect</span></a></li><li>no link</li></ul>')
employees_html = ('<section data-test-id="employees-at"><ul><li><a href="https://it.linkedin.com/in/davide-m-123?trk=a">'
                  '<h3 class="base-main-card__title">Davide M.</h3></a></li><li><a href="https://it.linkedin.com/in/luca">'
                  '<h3 class="base-main-card__title">Luca &amp; Co</h3></a></li></ul></section>')
roles = ["Head of Partnerships", "Responsabile Commerciale Gruppo Insoft", "Co-Founder & CTO", "Partner Account Manager",
         "Senior Partner", "CEO", "Sales Manager Italia", "Software Engineer", "Direttore Generale", "VP Business Development",
         "Business Development Representative", "", "Chief Sales Officer", "BDR", "Owner"]
site_html = """<html><head><title>ACME Informatica S.r.l. | Home</title><meta content="ACME Informatica" property="og:site_name">
<script>var x = "P.IVA 99999999999";</script><style>.a{}</style></head><body><div>Benvenuti</div>
<footer>ACME INFORMATICA SRL &ndash; P.IVA IT 072.071.200.10 - C.F. 07207120010<br>
Cod. Fisc. e Partita IVA: 01234567890</footer><a href="/contatti/">Contatti</a><a href="https://www.acme.it/privacy-policy">Privacy</a>
<a href="https://altro.it/contact">x</a><a href="mailto:a@b.it">m</a><a href="/chi-siamo">Chi siamo</a><a href="/azienda">Azienda</a>
<a href="https://www.linkedin.com/company/acme-informatica/">LinkedIn</a><a href="https://linkedin.com/company/setup">s</a>
<a href="https://it.linkedin.com/company/ACME-Group?x=1">g</a></body></html>"""

out = {
    "sorgente": subprocess.check_output(["git", "-C", str(en), "rev-parse", "--short", "HEAD"], text=True).strip(),
    "normalize_company_name": {n: e.normalize_company_name(n) for n in names},
    "name_similarity": [[a, b, e.name_similarity(a, b)] for a, b in pairs],
    "registrable_domain": {d: e.registrable_domain(d) for d in domains},
    "domain_label": {d: e.domain_label(d) for d in domains},
    "classify_input": {q: e.classify_input(q) for q in queries + domains},
    "slug_candidates": {q: e.slug_candidates(q, limit=3) for q in queries},
    "search_terms": [[q, m, h, e.search_terms(q, m, h)] for q, m, h in
                     [("https://www.data-services.it", "domain", "Data Services S.r.l."), ("THRON S.p.A.", "name", ""),
                      ("thron.com", "domain", "")]],
    "canonical_company_url": {q: e.canonical_company_url(q) for q in ["thron", "https://it.linkedin.com/company/thron?x=1", ""]},
    "extract_universal_name": {q: e.extract_universal_name(q) for q in ["thron", "https://it.linkedin.com/company/thron/", "https://x.it/a"]},
    "score": score_cases,
    "company_shell": cand(e.parse_company_shell(company, "thron")),
    "company_page": cand(e.parse_company_page(company, "thron")),
    "search_html": [cand(c) for c in e.parse_search_html(search_html)],
    "people_search": [person(p) for p in e.parse_people_search(people_json)],
    "profile_headline": list(e.parse_profile_headline(profile)),
    "people_page": [person(p) for p in e.parse_people_page(people_page)],
    "employees": [person(p) for p in e.parse_employees_section(employees_html)],
    "match_target_role": {r: e.match_target_role(r) for r in roles},
    "sorted": [p.name for p in sorted([e.PersonEntry(name=n, role=r, linkedin_url=f"u{i}") for i, (n, r) in enumerate(
        [("Zeta", "CEO"), ("alfa", "Software Engineer"), ("Beta", "Head of Partnerships"), ("Gamma", "Sales Manager"),
         ("delta", ""), ("Epsilon", "CEO"), ("ALFA", "Developer")])], key=e.sort_key)],
    "pick": [[ls, list(e.pick_name_and_headline(ls))] for ls in [
        ["Mario Rossi", "· 2nd", "He/Him", "Head of Sales"], ["Anna", "Anna", "500+ connections", "Connect"], [], ["  ", "X"],
        ["Luca", "x" * 201, "Founder"], ["Sara", "Product Owner | PSPO I"]]],
    "html_to_text": e._html_to_text(site_html),
    "vat_numbers_in": e.vat_numbers_in(site_html),
    "contains_vat": {v: e._contains_vat(site_html, v) for v in ["07207120010", "01234567890", "99999999999", "1234"]},
    "normalize_vat": {v: e.normalize_vat(v) for v in ["IT 072.071.200.10", "123", "RSSMRA80A01H501U", ""]},
    "name_on_page": [[n, u, e.name_on_page(n, site_html, u)] for n, u in
                     [("ACME Informatica S.r.l.", "https://www.acme.it/"), ("ACME Informatica S.r.l.", "https://www.foo.it/"),
                      ("Benvenuti Srl", "https://www.foo.it/"), ("XY", "https://www.xy.it/"), ("Nessuno Spa", "https://www.foo.it/")]],
    "page_titles": e._page_titles(site_html),
    "contact_urls": e._contact_urls("https://www.acme.it/", site_html),
    "site_urls": {w: e._site_urls(w) for w in ["www.acme.it/it/", "https://acme.it", "ACME S.P.A.", ""]},
    "slugs_regex": [m.group(1) for m in e._SITE_COMPANY_LINK_RE.finditer(site_html)],
}
dest = Path(__file__).resolve().parents[2] / "tests/AntiCrm.Enrichment.Tests/golden/linkedin.json"
dest.write_text(json.dumps(out, ensure_ascii=False, indent=1))
print(dest, "people_search:", len(out["people_search"]), "shell:", out["company_shell"])
