"""Benchmark SQLite vs PostgreSQL vs DuckDB su query che replicano quelle di AntiCrm.

    python bench.py --scale 1 [--reps 30] [--only read|write|conc|foot]
"""
import argparse
import json
import random
import statistics
import subprocess
import threading
import time

import duckdb
import psycopg

from common import WORK, duck_path, pg_dbname, pg_dsn, sqlite_connect, sqlite_path

ENGINES = ["sqlite", "pg", "duck"]

# ---------------------------------------------------------------- query di lettura
# parity: "rows" = stesse righe (ordinate), "count" = stesso numero di righe, "jaccard" = sovrapposizione degli id (FTS, motori diversi)
READS = {
    "fts_2_termini_prefisso": dict(parity="jaccard",
        sqlite="SELECT rowid FROM azienda_fts WHERE azienda_fts MATCH 'software* cloud*' ORDER BY bm25(azienda_fts) LIMIT 50",
        pg="SELECT id FROM aziende WHERE tsv @@ to_tsquery('simple','software:* & cloud:*') ORDER BY ts_rank(tsv, to_tsquery('simple','software:* & cloud:*')) DESC LIMIT 50",
        duck="SELECT id FROM (SELECT id, fts_main_azienda_testo.match_bm25(id,'software cloud', conjunctive:=1) s FROM azienda_testo) WHERE s IS NOT NULL ORDER BY s DESC LIMIT 50"),
    "fts_1_termine": dict(parity="jaccard",
        sqlite="SELECT rowid FROM azienda_fts WHERE azienda_fts MATCH 'consulenza*' ORDER BY bm25(azienda_fts) LIMIT 50",
        pg="SELECT id FROM aziende WHERE tsv @@ to_tsquery('simple','consulenza:*') ORDER BY ts_rank(tsv, to_tsquery('simple','consulenza:*')) DESC LIMIT 50",
        duck="SELECT id FROM (SELECT id, fts_main_azienda_testo.match_bm25(id,'consulenza') s FROM azienda_testo) WHERE s IS NOT NULL ORDER BY s DESC LIMIT 50"),
    "fts_contatti_nome": dict(parity="count_skip",
        sqlite="SELECT rowid FROM contatto_fts WHERE contatto_fts MATCH 'marco*' ORDER BY bm25(contatto_fts) LIMIT 50",
        pg="SELECT id FROM contatti WHERE tsv @@ to_tsquery('simple','marco:*') ORDER BY ts_rank(tsv, to_tsquery('simple','marco:*')) DESC LIMIT 50",
        duck=None),
    "json_eq_unindexed": dict(parity="rows",
        sqlite="SELECT Id FROM Aziende WHERE json_extract(CustomFields,'$.stato_verifica_sito')='match' AND json_extract(CustomFields,'$.localita_verificata') LIKE '%Milano%' ORDER BY Id",
        pg="SELECT id FROM aziende WHERE customfields->>'stato_verifica_sito'='match' AND customfields->>'localita_verificata' ILIKE '%Milano%' ORDER BY id",
        duck="SELECT id FROM aziende WHERE customfields->>'stato_verifica_sito'='match' AND customfields->>'localita_verificata' ILIKE '%Milano%' ORDER BY id"),
    "json_numerico": dict(parity="rows",
        sqlite="SELECT Id FROM Aziende WHERE json_extract(CustomFields,'$.dipendenti') > 100 ORDER BY Id",
        pg="SELECT id FROM aziende WHERE CASE WHEN jsonb_typeof(customfields->'dipendenti')='number' THEN (customfields->>'dipendenti')::numeric END > 100 ORDER BY id",
        duck="SELECT id FROM aziende WHERE TRY_CAST(customfields->>'dipendenti' AS DOUBLE) > 100 ORDER BY id"),
    "lista_paginata_join": dict(parity="count",
        sqlite="SELECT a.Id, a.RagioneSociale, a.Citta, (SELECT count(*) FROM Contatti c WHERE c.AziendaId=a.Id) FROM Aziende a WHERE a.QualificaId=1 ORDER BY a.RagioneSociale COLLATE NOCASE, a.Id LIMIT 50 OFFSET 1000",
        pg="SELECT a.id, a.ragionesociale, a.citta, (SELECT count(*) FROM contatti c WHERE c.aziendaid=a.id) FROM aziende a WHERE a.qualificaid=1 ORDER BY lower(a.ragionesociale), a.id LIMIT 50 OFFSET 1000",
        duck="SELECT a.id, a.ragionesociale, a.citta, (SELECT count(*) FROM contatti c WHERE c.aziendaid=a.id) FROM aziende a WHERE a.qualificaid=1 ORDER BY lower(a.ragionesociale), a.id LIMIT 50 OFFSET 1000"),
    "like_contiene_ragsoc": dict(parity="rows",
        sqlite="SELECT Id FROM Aziende WHERE RagioneSociale LIKE '%soft%' ORDER BY Id",
        pg="SELECT id FROM aziende WHERE ragionesociale ILIKE '%soft%' ORDER BY id",
        duck="SELECT id FROM aziende WHERE ragionesociale ILIKE '%soft%' ORDER BY id"),
    "join_aziende_contatti_agg": dict(parity="rows",
        sqlite="SELECT a.Id, count(*) n FROM Aziende a JOIN Contatti c ON c.AziendaId=a.Id WHERE c.Email LIKE '%.it' GROUP BY a.Id HAVING n>=2 ORDER BY n DESC, a.Id LIMIT 100",
        pg="SELECT a.id, count(*) n FROM aziende a JOIN contatti c ON c.aziendaid=a.id WHERE c.email ILIKE '%.it' GROUP BY a.id HAVING count(*)>=2 ORDER BY n DESC, a.id LIMIT 100",
        duck="SELECT a.id, count(*) n FROM aziende a JOIN contatti c ON c.aziendaid=a.id WHERE c.email ILIKE '%.it' GROUP BY a.id HAVING count(*)>=2 ORDER BY n DESC, a.id LIMIT 100"),
    "report_group_by_settore": dict(parity="rows",
        sqlite="SELECT coalesce(Settore,'-'), coalesce(Paese,'-'), count(*), round(sum(coalesce(Fatturato,0)),0), round(avg(Fatturato),0) FROM Aziende GROUP BY 1,2 ORDER BY 3 DESC, 1, 2",
        pg="SELECT coalesce(settore,'-'), coalesce(paese,'-'), count(*), round(sum(coalesce(fatturato,0))::numeric,0), round(avg(fatturato)::numeric,0) FROM aziende GROUP BY 1,2 ORDER BY 3 DESC, 1, 2",
        duck="SELECT coalesce(settore,'-'), coalesce(paese,'-'), count(*), round(sum(coalesce(fatturato,0)),0), round(avg(fatturato),0) FROM aziende GROUP BY 1,2 ORDER BY 3 DESC, 1, 2"),
    "report_per_mese": dict(parity="rows",
        sqlite="SELECT strftime('%Y-%m', CreatedAt) m, count(*) FROM Aziende GROUP BY m ORDER BY m",
        pg="SELECT to_char(createdat AT TIME ZONE 'UTC','YYYY-MM') m, count(*) FROM aziende GROUP BY m ORDER BY m",
        duck="SELECT strftime(createdat,'%Y-%m') m, count(*) FROM aziende GROUP BY m ORDER BY m"),
    "dashboard_storico_intervallo": dict(parity="rows",
        sqlite="SELECT Entita, count(*) FROM StoricoModifiche WHERE Data >= '2026-10-02' AND Data < '2026-10-10' GROUP BY Entita ORDER BY 2 DESC, 1",
        pg="SELECT entita, count(*) FROM storicomodifiche WHERE data >= '2026-10-02' AND data < '2026-10-10' GROUP BY entita ORDER BY 2 DESC, 1",
        duck="SELECT entita, count(*) FROM storicomodifiche WHERE data >= '2026-10-02' AND data < '2026-10-10' GROUP BY entita ORDER BY 2 DESC, 1"),
    "storico_per_entita": dict(parity="rows",
        sqlite="SELECT Id FROM StoricoModifiche WHERE Entita='Contatto' AND EntitaId=@C ORDER BY Data DESC, Id DESC LIMIT 50",
        pg="SELECT id FROM storicomodifiche WHERE entita='Contatto' AND entitaid=@C ORDER BY data DESC, id DESC LIMIT 50",
        duck="SELECT id FROM storicomodifiche WHERE entita='Contatto' AND entitaid=@C ORDER BY data DESC, id DESC LIMIT 50"),
    "storico_per_azienda": dict(parity="rows",
        sqlite="SELECT Id FROM StoricoModifiche WHERE AziendaId=@A ORDER BY Data DESC, Id DESC LIMIT 100",
        pg="SELECT id FROM storicomodifiche WHERE aziendaid=@A ORDER BY data DESC, id DESC LIMIT 100",
        duck="SELECT id FROM storicomodifiche WHERE aziendaid=@A ORDER BY data DESC, id DESC LIMIT 100"),
}
# indice "di espressione" sul JSON: SQLite e PostgreSQL lo supportano, DuckDB no (si valuta il prima/dopo)
JSON_INDEX = dict(
    sqlite="CREATE INDEX IF NOT EXISTS ix_json_stato ON Aziende (json_extract(CustomFields,'$.stato_verifica_sito'))",
    pg="CREATE INDEX IF NOT EXISTS ix_json_stato ON aziende ((customfields->>'stato_verifica_sito'))")
JSON_SELECTIVE = dict(
    sqlite="SELECT Id FROM Aziende WHERE json_extract(CustomFields,'$.stato_verifica_sito')='wrong_company' ORDER BY Id",
    pg="SELECT id FROM aziende WHERE customfields->>'stato_verifica_sito'='wrong_company' ORDER BY id",
    duck="SELECT id FROM aziende WHERE customfields->>'stato_verifica_sito'='wrong_company' ORDER BY id")


class Db:
    """Wrapper minimale: stessa interfaccia per i tre motori."""

    def __init__(self, engine, scale, readonly=False):
        self.engine = engine
        if engine == "sqlite":
            self.con = sqlite_connect(sqlite_path(scale), readonly)
        elif engine == "pg":
            self.con = psycopg.connect(pg_dsn(scale), autocommit=True)
        else:
            self.con = duckdb.connect(str(duck_path(scale)), read_only=readonly)
            self.con.execute("LOAD fts; LOAD json")

    def cursor(self):
        """Connessione/cursore indipendente per thread."""
        if self.engine == "duck":
            return self.con.cursor()
        return self.con

    def query(self, sql, con=None):
        c = con or self.con
        if self.engine == "pg":
            with c.cursor() as cur:
                cur.execute(sql)
                return cur.fetchall()
        return c.execute(sql).fetchall()

    def exec(self, sql, con=None):
        c = con or self.con
        if self.engine == "pg":
            c.execute(sql)
        else:
            c.execute(sql)


def norm(rows):
    out = []
    for r in rows:
        out.append(tuple(round(float(x), 2) if isinstance(x, (float,)) or type(x).__name__ == "Decimal" else x for x in r))
    return out


def timeit(fn, reps, warm=3):
    for _ in range(warm):
        fn()
    t = []
    for _ in range(reps):
        s = time.perf_counter()
        fn()
        t.append((time.perf_counter() - s) * 1000)
    t.sort()
    return statistics.median(t), t[max(0, int(len(t) * 0.95) - 1)]


def pick_ids(db):
    """Id realistici per le query puntuali (contatto e azienda con storico abbondante)."""
    rows = db.query("SELECT EntitaId, count(*) c FROM StoricoModifiche WHERE Entita='Contatto' GROUP BY 1 ORDER BY c DESC, 1 LIMIT 1"
                    if db.engine == "sqlite" else
                    "SELECT entitaid, count(*) c FROM storicomodifiche WHERE entita='Contatto' GROUP BY 1 ORDER BY c DESC, 1 LIMIT 1")
    rows2 = db.query("SELECT AziendaId, count(*) c FROM StoricoModifiche WHERE AziendaId IS NOT NULL GROUP BY 1 ORDER BY c DESC, 1 LIMIT 1"
                     if db.engine == "sqlite" else
                     "SELECT aziendaid, count(*) c FROM storicomodifiche WHERE aziendaid IS NOT NULL GROUP BY 1 ORDER BY c DESC, 1 LIMIT 1")
    return rows[0][0], rows2[0][0]


def bench_reads(scale, reps):
    dbs = {e: Db(e, scale, readonly=(e != "pg")) for e in ENGINES}
    cid, aid = pick_ids(dbs["sqlite"])
    results = {}
    print(f"\n=== LETTURE (scala x{scale}, {reps} ripetizioni, mediana / p95 in ms) ===")
    print(f"{'query':32}{'sqlite':>18}{'postgres':>18}{'duckdb':>18}   parità")
    for name, q in READS.items():
        row, outs = {}, {}
        for e in ENGINES:
            sql = q.get(e)
            if sql is None:
                row[e] = None
                continue
            sql = sql.replace("@C", str(cid)).replace("@A", str(aid))
            try:
                outs[e] = dbs[e].query(sql)
                row[e] = timeit(lambda s=sql, d=dbs[e]: d.query(s), reps)
            except Exception as ex:  # noqa: BLE001
                row[e] = f"ERR {type(ex).__name__}: {str(ex)[:60]}"
        parity = "-"
        base = outs.get("sqlite")
        if base is not None and q["parity"] != "count_skip":
            res = []
            for e in ("pg", "duck"):
                if e not in outs:
                    continue
                o = outs[e]
                if q["parity"] == "rows":
                    ok = norm(o) == norm(base)
                elif q["parity"] == "count":
                    ok = len(o) == len(base)
                else:
                    a, b = {r[0] for r in base}, {r[0] for r in o}
                    ok = f"J={len(a & b) / max(1, len(a | b)):.2f}"
                res.append(f"{e}:{'OK' if ok is True else ('DIFF' if ok is False else ok)}[{len(o)}]")
            parity = " ".join(res) + f" (sqlite[{len(base)}])"
        results[name] = {e: row[e] for e in ENGINES}
        cells = [(f"{v[0]:7.2f}/{v[1]:7.2f}" if isinstance(v, tuple) else ("n/d" if v is None else v)) for v in (row[e] for e in ENGINES)]
        print(f"{name:32}{cells[0]:>18}{cells[1]:>18}{cells[2]:>18}   {parity}")

    # parità FTS sul numero totale di match (il top-50 non è confrontabile: BM25 vs ts_rank, e con le repliche i punteggi sono a pari merito)
    print("\n-- parità FTS: numero di documenti che matchano")
    for label, sq, pq, dq in (
            ("software* cloud*", "SELECT count(*) FROM azienda_fts WHERE azienda_fts MATCH 'software* cloud*'",
             "SELECT count(*) FROM aziende WHERE tsv @@ to_tsquery('simple','software:* & cloud:*')",
             "SELECT count(*) FROM (SELECT fts_main_azienda_testo.match_bm25(id,'software cloud', conjunctive:=1) s FROM azienda_testo) WHERE s IS NOT NULL"),
            ("consulenza*", "SELECT count(*) FROM azienda_fts WHERE azienda_fts MATCH 'consulenza*'",
             "SELECT count(*) FROM aziende WHERE tsv @@ to_tsquery('simple','consulenza:*')",
             "SELECT count(*) FROM (SELECT fts_main_azienda_testo.match_bm25(id,'consulenza') s FROM azienda_testo) WHERE s IS NOT NULL")):
        print(f"  {label:20} sqlite={dbs['sqlite'].query(sq)[0][0]} pg={dbs['pg'].query(pq)[0][0]} duck={dbs['duck'].query(dq)[0][0]} (duck: senza prefissi)")

    # indice di espressione sul JSON (prima/dopo)
    print("\n-- filtro JSON selettivo, prima/dopo indice di espressione (mediana ms)")
    for e in ("sqlite", "pg"):
        sql = JSON_SELECTIVE[e]
        before = timeit(lambda: dbs[e].query(sql), reps)[0]
        if e == "sqlite":
            w = Db("sqlite", scale)
            w.exec(JSON_INDEX["sqlite"])
            w.con.close()
            dbs[e] = Db("sqlite", scale, readonly=True)
        else:
            dbs[e].exec(JSON_INDEX["pg"])
            dbs[e].exec("ANALYZE aziende")
        after = timeit(lambda: dbs[e].query(sql), reps)[0]
        print(f"  {e:8} prima {before:8.2f}  dopo {after:8.2f}")
        (dbs[e].exec if e == "pg" else lambda s: None)("DROP INDEX IF EXISTS ix_json_stato")
    dbs["duck"].con.close()
    if dbs["sqlite"].engine == "sqlite":
        w = Db("sqlite", scale)
        w.exec("DROP INDEX IF EXISTS ix_json_stato")
        w.con.close()
    return results


# ---------------------------------------------------------------- scritture
def write_txn(db, con, rnd, ids):
    """Transazione tipica: aggiorna un'azienda (fa scattare l'FTS) e scrive la riga di storico."""
    a = rnd.choice(ids)
    e = db.engine
    if e == "pg":
        with con.transaction():
            con.execute("UPDATE aziende SET note=%s, version=version+1, updatedat=now() WHERE id=%s", (f"bench {rnd.random()}", a))
            con.execute("INSERT INTO storicomodifiche (entita,entitaid,aziendaid,operazione,campo,valorevecchio,valorenuovo,utenteid,data,origine) "
                        "VALUES ('Azienda',%s,%s,2,'Note','a','b','bench',now(),1)", (a, a))
    elif e == "sqlite":
        con.execute("BEGIN IMMEDIATE")
        try:
            con.execute("UPDATE Aziende SET Note=?, Version=Version+1, UpdatedAt=datetime('now') WHERE Id=?", (f"bench {rnd.random()}", a))
            con.execute("INSERT INTO StoricoModifiche (Entita,EntitaId,AziendaId,Operazione,Campo,ValoreVecchio,ValoreNuovo,UtenteId,Data,Origine) "
                        "VALUES ('Azienda',?,?,2,'Note','a','b','bench',datetime('now'),1)", (a, a))
            con.execute("COMMIT")
        except Exception:
            con.execute("ROLLBACK")
            raise
    else:
        con.execute("BEGIN")
        try:
            con.execute("UPDATE aziende SET note=?, version=version+1, updatedat=now() WHERE id=?", (f"bench {rnd.random()}", a))
            con.execute("INSERT INTO storicomodifiche (id,entita,entitaid,aziendaid,operazione,campo,valorevecchio,valorenuovo,utenteid,data,origine) "
                        "VALUES (nextval('seq_storico'),'Azienda',?,?,2,'Note','a','b','bench',now(),1)", (a, a))
            con.execute("COMMIT")
        except Exception:
            con.execute("ROLLBACK")
            raise


def azienda_ids(db, n=2000):
    q = "SELECT Id FROM Aziende ORDER BY Id" if db.engine == "sqlite" else "SELECT id FROM aziende ORDER BY id"
    ids = [r[0] for r in db.query(q)]
    random.Random(1).shuffle(ids)
    return ids[:n]


def prepare_duck(db):
    mx = db.query("SELECT max(id) FROM storicomodifiche")[0][0]
    try:
        db.exec("DROP SEQUENCE IF EXISTS seq_storico")
    except Exception:  # noqa: BLE001
        pass
    db.exec(f"CREATE SEQUENCE seq_storico START {mx + 1}")


def bench_writes(scale, reps):
    print(f"\n=== SCRITTURE singole (transazione: UPDATE azienda + INSERT storico; con trigger/FTS dove esistono) ===")
    for e in ENGINES:
        db = Db(e, scale)
        if e == "duck":
            prepare_duck(db)
        ids = azienda_ids(db)
        rnd = random.Random(7)
        n = max(reps * 10, 200)
        lat = []
        t0 = time.perf_counter()
        for _ in range(n):
            s = time.perf_counter()
            write_txn(db, db.con, rnd, ids)
            lat.append((time.perf_counter() - s) * 1000)
        tot = time.perf_counter() - t0
        lat.sort()
        extra = " (nessun trigger FTS in DuckDB: confronto non equivalente)" if e == "duck" else ""
        print(f"  {e:8} {n / tot:8.0f} txn/s   p50 {statistics.median(lat):6.2f} ms   p95 {lat[int(len(lat) * .95) - 1]:6.2f} ms{extra}")
        db.con.close()

    print("\n=== BULK: 10.000 contatti in una transazione (nuove aziende collegate, con trigger FTS dove esistono) ===")
    for e in ENGINES:
        db = Db(e, scale)
        base = 900_000_000_000
        n = 10_000
        s = time.perf_counter()
        if e == "sqlite":
            c = db.con
            c.execute("BEGIN IMMEDIATE")
            for i in range(n):
                c.execute("INSERT OR IGNORE INTO Aziende (Id,CrmKey,RagioneSociale,QualificaId,CustomFields,Version,CreatedAt,UpdatedAt) VALUES (?,?,?,1,'{}',1,datetime('now'),datetime('now'))",
                          (base + i, f"BK{i}", f"Bulk {i}"))
                c.execute("INSERT INTO Contatti (Id,CrmKey,AziendaId,Nome,Cognome,Email,Principale,Attivo,CustomFields,Version,CreatedAt,UpdatedAt) VALUES (?,?,?,?,?,?,1,1,'{}',1,datetime('now'),datetime('now'))",
                          (base + i, f"BKC{i}", base + i, f"Nome{i}", f"Cognome{i}", f"bulk{i}@example.test"))
            c.execute("COMMIT")
            dt = time.perf_counter() - s
            c.execute("DELETE FROM Aziende WHERE Id >= ?", (base,))
        elif e == "pg":
            with db.con.transaction():
                cur = db.con.cursor()
                for i in range(n):
                    cur.execute("INSERT INTO aziende (id,crmkey,ragionesociale,qualificaid,customfields,version,createdat,updatedat) VALUES (%s,%s,%s,1,'{}',1,now(),now())",
                                (base + i, f"BK{i}", f"Bulk {i}"))
                    cur.execute("INSERT INTO contatti (id,crmkey,aziendaid,nome,cognome,email,principale,attivo,customfields,version,createdat,updatedat) VALUES (%s,%s,%s,%s,%s,%s,true,true,'{}',1,now(),now())",
                                (base + i, f"BKC{i}", base + i, f"Nome{i}", f"Cognome{i}", f"bulk{i}@example.test"))
            dt = time.perf_counter() - s
            db.con.execute("DELETE FROM aziende WHERE id >= %s", (base,))
        else:
            c = db.con
            c.execute("BEGIN")
            c.executemany("INSERT INTO aziende (id,crmkey,ragionesociale,qualificaid,customfields,version,createdat,updatedat) VALUES (?,?,?,1,'{}',1,now(),now())",
                          [(base + i, f"BK{i}", f"Bulk {i}") for i in range(n)])
            c.executemany("INSERT INTO contatti (id,crmkey,aziendaid,nome,cognome,email,principale,attivo,customfields,version,createdat,updatedat) VALUES (?,?,?,?,?,?,true,true,'{}',1,now(),now())",
                          [(base + i, f"BKC{i}", base + i, f"Nome{i}", f"Cognome{i}", f"bulk{i}@example.test") for i in range(n)])
            c.execute("COMMIT")
            dt = time.perf_counter() - s
            c.execute("DELETE FROM contatti WHERE id >= ?", (base,))
            c.execute("DELETE FROM aziende WHERE id >= ?", (base,))
        print(f"  {e:8} {dt:7.2f} s  ({n / dt:,.0f} contatti/s)")
        db.con.close()


# ---------------------------------------------------------------- concorrenza
def bench_conc(scale, seconds, writers_list):
    print(f"\n=== CONCORRENZA: N scrittori in parallelo (txn UPDATE+INSERT storico) + 2 lettori FTS, {seconds}s ===")
    print(f"{'motore':8}{'scrittori':>10}{'txn/s':>9}{'p50 ms':>9}{'p95 ms':>9}{'p99 ms':>9}{'errori':>8}{'letture/s':>11}{'read p95':>10}")
    for e in ENGINES:
        for n in writers_list:
            db = Db(e, scale)
            if e == "duck":
                prepare_duck(db)
            ids = azienda_ids(db, 4000)
            lat, errs, reads, rlat = [], [0], [0], []
            lock = threading.Lock()
            stop = time.perf_counter() + seconds

            def writer(k):
                con = Db(e, scale).con if e != "duck" else db.cursor()
                rnd = random.Random(100 + k)
                mine = ids[k::n] if n > 1 else ids  # righe disgiunte: misura il motore, non i conflitti applicativi
                local = []
                while time.perf_counter() < stop:
                    s = time.perf_counter()
                    try:
                        write_txn(db, con, rnd, mine)
                        local.append((time.perf_counter() - s) * 1000)
                    except Exception as ex:  # noqa: BLE001
                        with lock:
                            errs[0] += 1
                            if errs[0] <= 2:
                                print(f"    ! {e} errore: {type(ex).__name__}: {str(ex)[:90]}")
                with lock:
                    lat.extend(local)

            def reader(k):
                con = (Db(e, scale, readonly=(e == "sqlite")).con if e != "duck" else db.cursor())
                wrapper = Db.__new__(Db)
                wrapper.engine, wrapper.con = e, con
                sql = READS["fts_2_termini_prefisso"][e]
                local = []
                while time.perf_counter() < stop:
                    s = time.perf_counter()
                    try:
                        wrapper.query(sql)
                        local.append((time.perf_counter() - s) * 1000)
                    except Exception:  # noqa: BLE001
                        pass
                with lock:
                    reads[0] += len(local)
                    rlat.extend(local)

            ths = [threading.Thread(target=writer, args=(k,)) for k in range(n)] + [threading.Thread(target=reader, args=(k,)) for k in range(2)]
            [t.start() for t in ths]
            [t.join() for t in ths]
            lat.sort()
            rlat.sort()
            p = lambda arr, q: arr[min(len(arr) - 1, int(len(arr) * q))] if arr else float("nan")  # noqa: E731
            print(f"{e:8}{n:>10}{len(lat) / seconds:>9.0f}{p(lat, .5):>9.2f}{p(lat, .95):>9.2f}{p(lat, .99):>9.2f}{errs[0]:>8}{reads[0] / seconds:>11.0f}{p(rlat, .95):>10.2f}")
            db.con.close()


# ---------------------------------------------------------------- footprint
def bench_foot(scale):
    print(f"\n=== FOOTPRINT E BACKUP (scala x{scale}) ===")
    sp = sqlite_path(scale)
    sz = sum(p.stat().st_size for p in (sp, sp.with_name(sp.name + "-wal"), sp.with_name(sp.name + "-shm")) if p.exists())
    s = time.perf_counter()
    src = sqlite_connect(sp, readonly=True)
    import sqlite3
    dst = sqlite3.connect(WORK / "bk.db")
    src.backup(dst)
    dst.close()
    src.close()
    t_sqlite = time.perf_counter() - s
    (WORK / "bk.db").unlink(missing_ok=True)
    print(f"  sqlite   disco {sz / 1e6:7.0f} MB   backup (online backup API) {t_sqlite:6.2f} s")
    with psycopg.connect(pg_dsn(scale), autocommit=True) as pg:
        size = pg.execute("SELECT pg_database_size(current_database())").fetchone()[0]
    s = time.perf_counter()
    subprocess.run(["pg_dump", "-Fc", "-f", str(WORK / "bk.dump"), pg_dbname(scale)], check=True)
    t_dump = time.perf_counter() - s
    dump_size = (WORK / "bk.dump").stat().st_size
    (WORK / "bk.dump").unlink(missing_ok=True)
    print(f"  postgres disco {size / 1e6:7.0f} MB   backup (pg_dump -Fc) {t_dump:6.2f} s  ({dump_size / 1e6:.0f} MB compresso)")
    dp = duck_path(scale)
    print(f"  duckdb   disco {dp.stat().st_size / 1e6:7.0f} MB   backup = copia file (checkpoint)")


if __name__ == "__main__":
    ap = argparse.ArgumentParser()
    ap.add_argument("--scale", type=int, default=1)
    ap.add_argument("--reps", type=int, default=30)
    ap.add_argument("--seconds", type=int, default=10)
    ap.add_argument("--writers", default="1,4,8")
    ap.add_argument("--only", action="append", choices=["read", "write", "conc", "foot"])
    a = ap.parse_args()
    only = a.only or ["read", "write", "conc", "foot"]
    if "read" in only:
        bench_reads(a.scale, a.reps)
    if "write" in only:
        bench_writes(a.scale, a.reps)
    if "conc" in only:
        bench_conc(a.scale, a.seconds, [int(x) for x in a.writers.split(",")])
    if "foot" in only:
        bench_foot(a.scale)
