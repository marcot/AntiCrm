# "Find LinkedIn page" benchmark against enrich.py

Takes three groups of companies from the CRM, crossed with the answers already computed by the benchmark
(`lead-list-enrichment/cache_*`):

- `pos_site`: the benchmark found the page and the company has a website;
- `pos_nosite`: the benchmark found the page and the company has no website;
- `neg`: the benchmark found no page (the right answer is "no proposal", with few exceptions).

For each one it calls `POST /api/diagnostica/linkedin-pagina` (same sequence as the enrichment, **without writing
data**) and prints the page found, confidence and status. It uses the LinkedIn cookie of the user you log in with:
each company costs about ten requests to LinkedIn, so keep `N` low (5–10).

```
ANTICRM_EMAIL=… ANTICRM_PASSWORD=… python3 tools/bench-linkedin-pagina/bench.py 8 7 /tmp/out.jsonl
```

How to read it: in the `pos_*` groups the expected page must match (recall); in `neg` proposals must be
rare and, when present, have confidence < 80 (precision).
