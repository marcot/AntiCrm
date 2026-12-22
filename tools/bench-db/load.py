"""Costruisce i dataset del benchmark partendo da una copia del DB reale.

    python load.py --scale 1            # dataset reale
    python load.py --scale 10           # reale replicato 10 volte (Id con offset, chiavi uniche)

Produce, per ogni scala: SQLite (con FTS5 e trigger copiati dal DB reale), PostgreSQL (database dedicato
anticrm_bench_xN) e DuckDB. Non tocca mai data/anticrm.db: lavora sulla copia in $BENCH_DIR/real.db.
"""
import argparse
import sqlite3
import time

import duckdb
import psycopg

from common import (AZ_TESTO, CT_TESTO, PG_ADMIN_DSN, REAL_DB, STRIDE, WORK, duck_path, pg_dbname, pg_dsn,
                    sqlite_connect, sqlite_path)

AZ = ["Id", "CrmKey", "PartitaIva", "RagioneSociale", "QualificaId", "Fatturato", "Sito", "Telefono", "Citta",
      "Provincia", "Note", "CustomFields", "Version", "CreatedAt", "UpdatedAt", "Paese", "Settore"]
CT = ["Id", "CrmKey", "AziendaId", "Nome", "Cognome", "Ruolo", "Email", "Telefono", "Principale", "Attivo", "Note",
      "CustomFields", "CategoriaRuolo", "LinkedInHeadline", "AziendaAttualeDichiarata", "Version", "CreatedAt",
      "UpdatedAt"]
ST = ["Id", "Entita", "EntitaId", "AziendaId", "Operazione", "Campo", "ValoreVecchio", "ValoreNuovo", "UtenteId",
      "Data", "Origine"]

SQLITE_DDL = """
CREATE TABLE Aziende (Id INTEGER PRIMARY KEY AUTOINCREMENT, CrmKey TEXT NOT NULL, PartitaIva TEXT, RagioneSociale TEXT NOT NULL,
  QualificaId INTEGER NOT NULL, Fatturato REAL, Sito TEXT, Telefono TEXT, Citta TEXT, Provincia TEXT, Note TEXT,
  CustomFields TEXT NOT NULL, Version INTEGER NOT NULL, CreatedAt TEXT NOT NULL, UpdatedAt TEXT NOT NULL, Paese TEXT, Settore TEXT);
CREATE TABLE Contatti (Id INTEGER PRIMARY KEY AUTOINCREMENT, CrmKey TEXT NOT NULL,
  AziendaId INTEGER NOT NULL REFERENCES Aziende(Id) ON DELETE CASCADE, Nome TEXT NOT NULL, Cognome TEXT, Ruolo TEXT, Email TEXT,
  Telefono TEXT, Principale INTEGER NOT NULL, Attivo INTEGER NOT NULL, Note TEXT, CustomFields TEXT NOT NULL, CategoriaRuolo TEXT,
  LinkedInHeadline TEXT, AziendaAttualeDichiarata TEXT, Version INTEGER NOT NULL, CreatedAt TEXT NOT NULL, UpdatedAt TEXT NOT NULL);
CREATE TABLE StoricoModifiche (Id INTEGER PRIMARY KEY AUTOINCREMENT, Entita TEXT NOT NULL, EntitaId INTEGER NOT NULL, AziendaId INTEGER,
  Operazione INTEGER NOT NULL, Campo TEXT NOT NULL, ValoreVecchio TEXT, ValoreNuovo TEXT, UtenteId TEXT NOT NULL, Data TEXT NOT NULL,
  Origine INTEGER NOT NULL);
"""
SQLITE_INDEXES = """
CREATE UNIQUE INDEX IX_Aziende_CrmKey ON Aziende (CrmKey);
CREATE UNIQUE INDEX IX_Aziende_PartitaIva ON Aziende (PartitaIva) WHERE PartitaIva IS NOT NULL;
CREATE INDEX IX_Aziende_QualificaId ON Aziende (QualificaId);
CREATE INDEX IX_Aziende_RagioneSociale ON Aziende (RagioneSociale);
CREATE INDEX IX_Aziende_Paese_Settore ON Aziende (Paese, Settore);
CREATE UNIQUE INDEX IX_Contatti_CrmKey ON Contatti (CrmKey);
CREATE UNIQUE INDEX IX_Contatti_Email ON Contatti (Email) WHERE Email IS NOT NULL;
CREATE UNIQUE INDEX IX_Contatti_Principale ON Contatti (AziendaId) WHERE Principale = 1;
CREATE INDEX IX_Contatti_AziendaId_CategoriaRuolo ON Contatti (AziendaId, CategoriaRuolo);
CREATE INDEX IX_Storico_AziendaId_Data ON StoricoModifiche (AziendaId, Data);
CREATE INDEX IX_Storico_Entita_EntitaId_Data ON StoricoModifiche (Entita, EntitaId, Data);
CREATE INDEX IX_Storico_UtenteId_Data ON StoricoModifiche (UtenteId, Data);
CREATE INDEX IX_Storico_Data ON StoricoModifiche (Data);
"""


def build_sqlite(scale: int):
    path = sqlite_path(scale)
    for suffix in ("", "-wal", "-shm"):
        path.with_name(path.name + suffix).unlink(missing_ok=True)
    t0 = time.time()
    con = sqlite_connect(path)
    con.execute("PRAGMA foreign_keys=OFF")
    con.executescript(SQLITE_DDL)
    con.execute(f"ATTACH 'file:{REAL_DB}?mode=ro' AS r")
    for k in range(scale):
        off, suf = k * STRIDE, ("" if k == 0 else f"#{k}")
        con.execute("BEGIN")
        con.execute(f"""INSERT INTO Aziende SELECT Id+{off}, CrmKey||'{suf}',
            CASE WHEN PartitaIva IS NULL THEN NULL ELSE PartitaIva||'{suf}' END, RagioneSociale, QualificaId, Fatturato, Sito,
            Telefono, Citta, Provincia, Note, CustomFields, Version, CreatedAt, UpdatedAt, Paese, Settore FROM r.Aziende""")
        con.execute(f"""INSERT INTO Contatti SELECT Id+{off}, CrmKey||'{suf}', AziendaId+{off}, Nome, Cognome, Ruolo,
            CASE WHEN Email IS NULL THEN NULL ELSE Email||'{suf}' END, Telefono, Principale, Attivo, Note, CustomFields,
            CategoriaRuolo, LinkedInHeadline, AziendaAttualeDichiarata, Version, CreatedAt, UpdatedAt FROM r.Contatti""")
        con.execute(f"""INSERT INTO StoricoModifiche SELECT Id+{off}, Entita,
            CASE WHEN Entita IN ('Azienda','Contatto') THEN EntitaId+{off} ELSE EntitaId END,
            CASE WHEN AziendaId IS NULL THEN NULL ELSE AziendaId+{off} END, Operazione, Campo, ValoreVecchio, ValoreNuovo,
            UtenteId, Data, Origine FROM r.StoricoModifiche""")
        con.execute("COMMIT")
    con.executescript(SQLITE_INDEXES)
    # FTS5 e trigger: stessa definizione del DB reale (Data/Fts.cs), così i costi di scrittura sono quelli veri.
    ddl = dict(con.execute("SELECT name, sql FROM r.sqlite_master WHERE name IN ('azienda_fts','contatto_fts')"))
    triggers = [s for (s,) in con.execute(
        "SELECT sql FROM r.sqlite_master WHERE type='trigger' AND (name LIKE 'trg_aziende_fts%' OR name LIKE 'trg_contatti_fts%')")]
    con.execute("DETACH r")
    for sql in ddl.values():
        con.execute(sql)
    con.execute(f"INSERT INTO azienda_fts(rowid, testo) SELECT a.Id, {AZ_TESTO} FROM Aziende a")
    con.execute(f"INSERT INTO contatto_fts(rowid, testo) SELECT c.Id, {CT_TESTO} FROM Contatti c")
    for sql in triggers:
        con.execute(sql)
    con.execute("PRAGMA foreign_keys=ON")
    con.execute("PRAGMA optimize")
    con.execute("ANALYZE")
    con.execute("PRAGMA wal_checkpoint(TRUNCATE)")
    n = {t: con.execute(f"SELECT count(*) FROM {t}").fetchone()[0] for t in ("Aziende", "Contatti", "StoricoModifiche")}
    print(f"[sqlite x{scale}] {n} in {time.time() - t0:.1f}s, {path.stat().st_size / 1e6:.0f} MB, {len(triggers)} trigger FTS")
    con.close()

    # testo indicizzato, riusato da PostgreSQL (tsvector) e DuckDB (fts) per partire dallo stesso contenuto.
    tpath = WORK / f"testo_x{scale}.db"
    tpath.unlink(missing_ok=True)
    t = sqlite3.connect(f"file:{tpath}?mode=rwc", uri=True)
    t.execute("CREATE TABLE azienda_testo (id INTEGER PRIMARY KEY, testo TEXT)")
    t.execute("CREATE TABLE contatto_testo (id INTEGER PRIMARY KEY, testo TEXT)")
    t.execute(f"ATTACH 'file:{path}?mode=ro' AS b")
    t.execute(f"INSERT INTO azienda_testo SELECT a.Id, {AZ_TESTO} FROM b.Aziende a")
    t.execute(f"INSERT INTO contatto_testo SELECT c.Id, {CT_TESTO} FROM b.Contatti c")
    t.commit()
    t.close()


PG_DDL = """
CREATE EXTENSION IF NOT EXISTS unaccent; CREATE EXTENSION IF NOT EXISTS pg_trgm;
CREATE FUNCTION f_unaccent(text) RETURNS text LANGUAGE sql IMMUTABLE PARALLEL SAFE AS $$ SELECT public.unaccent('public.unaccent', $1) $$;
CREATE TABLE aziende (id bigserial PRIMARY KEY, crmkey text NOT NULL, partitaiva text, ragionesociale text NOT NULL, qualificaid int NOT NULL,
  fatturato double precision, sito text, telefono text, citta text, provincia text, note text, customfields jsonb NOT NULL,
  version int NOT NULL, createdat timestamptz NOT NULL, updatedat timestamptz NOT NULL, paese text, settore text, tsv tsvector);
CREATE TABLE contatti (id bigserial PRIMARY KEY, crmkey text NOT NULL, aziendaid bigint NOT NULL REFERENCES aziende(id) ON DELETE CASCADE,
  nome text NOT NULL, cognome text, ruolo text, email text, telefono text, principale boolean NOT NULL, attivo boolean NOT NULL, note text,
  customfields jsonb NOT NULL, categoriaruolo text, linkedinheadline text, aziendaattualedichiarata text, version int NOT NULL,
  createdat timestamptz NOT NULL, updatedat timestamptz NOT NULL, tsv tsvector);
CREATE TABLE storicomodifiche (id bigserial PRIMARY KEY, entita text NOT NULL, entitaid bigint NOT NULL, aziendaid bigint, operazione int NOT NULL,
  campo text NOT NULL, valorevecchio text, valorenuovo text, utenteid text NOT NULL, data timestamptz NOT NULL, origine int NOT NULL);
CREATE TABLE azienda_testo (id bigint PRIMARY KEY, testo text);
CREATE TABLE contatto_testo (id bigint PRIMARY KEY, testo text);
"""
PG_INDEXES = """
CREATE UNIQUE INDEX ix_aziende_crmkey ON aziende (crmkey);
CREATE UNIQUE INDEX ix_aziende_partitaiva ON aziende (partitaiva) WHERE partitaiva IS NOT NULL;
CREATE INDEX ix_aziende_qualificaid ON aziende (qualificaid);
CREATE INDEX ix_aziende_ragionesociale ON aziende (ragionesociale);
CREATE INDEX ix_aziende_paese_settore ON aziende (paese, settore);
CREATE INDEX ix_aziende_tsv ON aziende USING gin (tsv);
CREATE UNIQUE INDEX ix_contatti_crmkey ON contatti (crmkey);
CREATE UNIQUE INDEX ix_contatti_email ON contatti (email) WHERE email IS NOT NULL;
CREATE UNIQUE INDEX ix_contatti_principale ON contatti (aziendaid) WHERE principale;
CREATE INDEX ix_contatti_aziendaid_cat ON contatti (aziendaid, categoriaruolo);
CREATE INDEX ix_contatti_tsv ON contatti USING gin (tsv);
CREATE INDEX ix_storico_aziendaid_data ON storicomodifiche (aziendaid, data);
CREATE INDEX ix_storico_entita ON storicomodifiche (entita, entitaid, data);
CREATE INDEX ix_storico_utente ON storicomodifiche (utenteid, data);
CREATE INDEX ix_storico_data ON storicomodifiche (data);
"""
# Equivalente PostgreSQL dei trigger FTS di SQLite: ad ogni scrittura su contatti/aziende si ricalcola il tsvector.
PG_TRIGGERS = """
CREATE FUNCTION az_testo(a aziende) RETURNS text LANGUAGE sql STABLE AS $$
 SELECT coalesce(a.crmkey,'')||' '||coalesce(a.partitaiva,'')||' '||a.ragionesociale||' '||coalesce(a.citta,'')||' '||coalesce(a.provincia,'')||' '||
  coalesce(a.sito,'')||' '||coalesce(a.telefono,'')||' '||coalesce(a.note,'')||' '||
  coalesce((SELECT string_agg(j.value #>> '{}', ' ') FROM jsonb_each(a.customfields) j WHERE jsonb_typeof(j.value)='string'),'')||' '||
  coalesce((SELECT string_agg(coalesce(c.nome,'')||' '||coalesce(c.cognome,'')||' '||coalesce(c.email,'')||' '||coalesce(c.ruolo,''),' ')
            FROM contatti c WHERE c.aziendaid = a.id),'') $$;
CREATE FUNCTION ct_testo(c contatti) RETURNS text LANGUAGE sql STABLE AS $$
 SELECT coalesce(c.crmkey,'')||' '||c.nome||' '||coalesce(c.cognome,'')||' '||coalesce(c.email,'')||' '||coalesce(c.ruolo,'')||' '||
  coalesce(c.telefono,'')||' '||coalesce(c.note,'')||' '||coalesce(c.linkedinheadline,'')||' '||coalesce(c.aziendaattualedichiarata,'')||' '||
  coalesce((SELECT string_agg(j.value #>> '{}', ' ') FROM jsonb_each(c.customfields) j WHERE jsonb_typeof(j.value)='string'),'')||' '||
  coalesce((SELECT a.ragionesociale||' '||coalesce(a.partitaiva,'')||' '||a.crmkey FROM aziende a WHERE a.id = c.aziendaid),'') $$;
CREATE FUNCTION refresh_fts(p_azienda bigint) RETURNS void LANGUAGE plpgsql AS $$
BEGIN
  UPDATE aziende a SET tsv = to_tsvector('simple', f_unaccent(az_testo(a))) WHERE a.id = p_azienda;
  UPDATE contatti c SET tsv = to_tsvector('simple', f_unaccent(ct_testo(c))) WHERE c.aziendaid = p_azienda;
END $$;
CREATE FUNCTION trg_contatti_fts() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
  IF TG_OP <> 'DELETE' THEN
    IF pg_trigger_depth() < 2 THEN PERFORM refresh_fts(NEW.aziendaid); END IF;
  END IF;
  IF TG_OP <> 'INSERT' AND (TG_OP = 'DELETE' OR OLD.aziendaid <> NEW.aziendaid) THEN
    IF pg_trigger_depth() < 2 THEN PERFORM refresh_fts(OLD.aziendaid); END IF;
  END IF;
  RETURN NULL;
END $$;
CREATE FUNCTION trg_aziende_fts() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
  IF pg_trigger_depth() < 2 THEN PERFORM refresh_fts(NEW.id); END IF;
  RETURN NULL;
END $$;
CREATE TRIGGER t_contatti_fts AFTER INSERT OR UPDATE OF nome,cognome,email,ruolo,telefono,note,customfields,aziendaid OR DELETE ON contatti
  FOR EACH ROW EXECUTE FUNCTION trg_contatti_fts();
CREATE TRIGGER t_aziende_fts AFTER UPDATE OF crmkey,partitaiva,ragionesociale,citta,provincia,sito,telefono,note,customfields ON aziende
  FOR EACH ROW EXECUTE FUNCTION trg_aziende_fts();
"""


def _copy(cur, table, cols, rows):
    with cur.copy(f"COPY {table} ({','.join(c.lower() for c in cols)}) FROM STDIN") as cp:
        for row in rows:
            cp.write_row(row)


def build_pg(scale: int):
    t0 = time.time()
    name = pg_dbname(scale)
    with psycopg.connect(PG_ADMIN_DSN, autocommit=True) as admin:
        admin.execute(f'DROP DATABASE IF EXISTS "{name}" WITH (FORCE)')
        admin.execute(f'CREATE DATABASE "{name}"')
    src = sqlite_connect(sqlite_path(scale), readonly=True)
    tst = sqlite3.connect(WORK / f"testo_x{scale}.db")
    with psycopg.connect(pg_dsn(scale), autocommit=True) as pg:
        pg.execute(PG_DDL)
        cur = pg.cursor()
        for table, cols, sqlite_table in (("aziende", AZ, "Aziende"), ("contatti", CT, "Contatti"),
                                          ("storicomodifiche", ST, "StoricoModifiche")):
            _copy(cur, table, cols, src.execute(f"SELECT {','.join(cols)} FROM {sqlite_table} ORDER BY Id"))
        _copy(cur, "azienda_testo", ["id", "testo"], tst.execute("SELECT id, testo FROM azienda_testo"))
        _copy(cur, "contatto_testo", ["id", "testo"], tst.execute("SELECT id, testo FROM contatto_testo"))
        pg.execute("UPDATE aziende a SET tsv = to_tsvector('simple', f_unaccent(t.testo)) FROM azienda_testo t WHERE t.id = a.id")
        pg.execute("UPDATE contatti c SET tsv = to_tsvector('simple', f_unaccent(t.testo)) FROM contatto_testo t WHERE t.id = c.id")
        pg.execute("DROP TABLE azienda_testo; DROP TABLE contatto_testo")
        pg.execute("SELECT setval(pg_get_serial_sequence('aziende','id'), (SELECT max(id) FROM aziende))")
        pg.execute("SELECT setval(pg_get_serial_sequence('contatti','id'), (SELECT max(id) FROM contatti))")
        pg.execute("SELECT setval(pg_get_serial_sequence('storicomodifiche','id'), (SELECT max(id) FROM storicomodifiche))")
        pg.execute(PG_INDEXES)
        pg.execute(PG_TRIGGERS)
        pg.execute("VACUUM ANALYZE")
        size = pg.execute("SELECT pg_database_size(current_database())").fetchone()[0]
    print(f"[postgres x{scale}] caricato in {time.time() - t0:.1f}s, {size / 1e6:.0f} MB")


def build_duck(scale: int):
    t0 = time.time()
    path = duck_path(scale)
    path.unlink(missing_ok=True)
    path.with_name(path.name + ".wal").unlink(missing_ok=True)
    con = duckdb.connect(str(path))
    con.execute("INSTALL sqlite; LOAD sqlite; INSTALL fts; LOAD fts; INSTALL json; LOAD json")
    con.execute(f"ATTACH '{sqlite_path(scale)}' AS s (TYPE sqlite, READ_ONLY)")
    con.execute(f"ATTACH '{WORK / f'testo_x{scale}.db'}' AS t (TYPE sqlite, READ_ONLY)")
    con.execute("""CREATE TABLE aziende AS SELECT Id id, CrmKey crmkey, PartitaIva partitaiva, RagioneSociale ragionesociale,
        QualificaId qualificaid, Fatturato fatturato, Sito sito, Telefono telefono, Citta citta, Provincia provincia, Note note,
        CustomFields::JSON customfields, Version version, CAST(CreatedAt AS TIMESTAMP) createdat, CAST(UpdatedAt AS TIMESTAMP) updatedat,
        Paese paese, Settore settore FROM s.Aziende""")
    con.execute("""CREATE TABLE contatti AS SELECT Id id, CrmKey crmkey, AziendaId aziendaid, Nome nome, Cognome cognome, Ruolo ruolo,
        Email email, Telefono telefono, Principale::BOOLEAN principale, Attivo::BOOLEAN attivo, Note note, CustomFields::JSON customfields,
        CategoriaRuolo categoriaruolo, LinkedInHeadline linkedinheadline, AziendaAttualeDichiarata aziendaattualedichiarata, Version version,
        CAST(CreatedAt AS TIMESTAMP) createdat, CAST(UpdatedAt AS TIMESTAMP) updatedat FROM s.Contatti""")
    con.execute("""CREATE TABLE storicomodifiche AS SELECT Id id, Entita entita, EntitaId entitaid, AziendaId aziendaid, Operazione operazione,
        Campo campo, ValoreVecchio valorevecchio, ValoreNuovo valorenuovo, UtenteId utenteid, CAST(Data AS TIMESTAMP) data, Origine origine
        FROM s.StoricoModifiche""")
    con.execute("CREATE TABLE azienda_testo AS SELECT id, testo FROM t.azienda_testo")
    con.execute("CREATE TABLE contatto_testo AS SELECT id, testo FROM t.contatto_testo")
    for ddl in ("CREATE UNIQUE INDEX ix_aziende_pk ON aziende (id)", "CREATE INDEX ix_aziende_ragionesociale ON aziende (ragionesociale)",
                "CREATE INDEX ix_aziende_paese_settore ON aziende (paese, settore)",
                "CREATE UNIQUE INDEX ix_contatti_pk ON contatti (id)", "CREATE INDEX ix_contatti_aziendaid ON contatti (aziendaid)",
                "CREATE INDEX ix_storico_aziendaid_data ON storicomodifiche (aziendaid, data)",
                "CREATE INDEX ix_storico_entita ON storicomodifiche (entita, entitaid, data)",
                "CREATE INDEX ix_storico_data ON storicomodifiche (data)"):
        con.execute(ddl)
    con.execute("PRAGMA create_fts_index('azienda_testo', 'id', 'testo', stemmer='none', stopwords='none', strip_accents=1, overwrite=1)")
    con.execute("DETACH s; DETACH t")
    con.execute("CHECKPOINT")
    con.close()
    print(f"[duckdb x{scale}] caricato in {time.time() - t0:.1f}s, {path.stat().st_size / 1e6:.0f} MB")


if __name__ == "__main__":
    ap = argparse.ArgumentParser()
    ap.add_argument("--scale", type=int, default=1)
    ap.add_argument("--only", choices=["sqlite", "pg", "duck"], action="append")
    a = ap.parse_args()
    WORK.mkdir(parents=True, exist_ok=True)
    only = a.only or ["sqlite", "pg", "duck"]
    if "sqlite" in only:
        build_sqlite(a.scale)
    if "pg" in only:
        build_pg(a.scale)
    if "duck" in only:
        build_duck(a.scale)
