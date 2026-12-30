# DB benchmark: SQLite vs PostgreSQL vs DuckDB

Comparison on queries and writes that replicate AntiCrm's (FTS, JSON filters, reports, history, concurrent writes).

```bash
python3 -m venv .venv && .venv/bin/pip install -r requirements.txt
export BENCH_DIR=/path/outside/the/repo            # contains real data: never inside the repo
sqlite3 "file:../../data/anticrm.db?mode=ro" ".backup $BENCH_DIR/real.db"   # working copy
.venv/bin/python load.py --scale 10                # 1 = real data, 10 = replicated 10 times
.venv/bin/python bench.py --scale 10               # --only read|write|conc|foot
```

Requirements: local PostgreSQL (user with CREATEDB, `unaccent` and `pg_trgm` extensions); the databases created are named `anticrm_bench_xN`.
`write`/`conc` modify the datasets: reload with `load.py` before repeating the measurements.
Limits: PostgreSQL over a local socket (no network latency); PostgreSQL FTS with the `simple` config + `unaccent`; DuckDB without FTS triggers or prefixes.
