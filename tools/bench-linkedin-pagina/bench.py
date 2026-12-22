# Confronta «Trova pagina LinkedIn» (endpoint diagnostico, nessuna scrittura) con le risposte di enrich.py.
# Uso: ANTICRM_EMAIL=… ANTICRM_PASSWORD=… python3 tools/bench-linkedin-pagina/bench.py N SEED out.jsonl  (N aziende per gruppo)
import json,glob,sqlite3,re,sys,random,time,os,urllib.request,http.cookiejar
B=os.environ.get('BENCH_DIR','../lead-list-enrichment')
bench={}
for f in glob.glob(B+'/cache_companies/*.json')+glob.glob(B+'/cache_aziende*/*.json'):
    try: j=json.load(open(f))
    except: continue
    p=(j.get('fase1') or {}).get('payload') or j.get('payload') or {}
    bench[j['input'].get('partita_iva') or j['input'].get('key')]=p
def slug(u):
    m=re.search(r'company/([^/?#]+)',u or ''); return m.group(1).lower().rstrip('/') if m else ''
db=sqlite3.connect(os.environ.get('ANTICRM_DB','data/anticrm.db'))
rows=db.execute("select PartitaIva,RagioneSociale,Sito,Citta,Provincia,LinkedInAzienda from Aziende").fetchall()
pos=[r for r in rows if r[5] and slug(r[5]) and slug(bench.get(r[0],{}).get('pagina_linkedin_aziendale'))==slug(r[5])]
pos_site=[r for r in pos if r[2] and r[2].startswith('http')]; pos_nosite=[r for r in pos if not (r[2] or '').startswith('http')]
neg=[r for r in rows if not r[5] and r[0] in bench and not bench[r[0]].get('pagina_linkedin_aziendale')]
random.seed(int(sys.argv[2]) if len(sys.argv)>2 else 7)
n=int(sys.argv[1])
sample=[('pos_site',r) for r in random.sample(pos_site,n)]+[('pos_nosite',r) for r in random.sample(pos_nosite,n)]+[('neg',r) for r in random.sample(neg,n)]
print(len(pos_site),len(pos_nosite),len(neg),file=sys.stderr)
cj=http.cookiejar.CookieJar(); op=urllib.request.build_opener(urllib.request.HTTPCookieProcessor(cj))
pw=os.environ['ANTICRM_PASSWORD']; em=os.environ['ANTICRM_EMAIL']
op.open('http://localhost:5080/api/auth/csrf')
def tok(): return next(c.value for c in cj if c.name=='XSRF-TOKEN')
def post(path,body):
    rq=urllib.request.Request('http://localhost:5080'+path,json.dumps(body).encode(),{'Content-Type':'application/json','X-XSRF-TOKEN':tok()})
    return json.load(op.open(rq,timeout=300))
try: post('/api/auth/login',{'email':em,'password':pw})
except Exception as e: print('login',e); sys.exit(1)
op.open('http://localhost:5080/api/auth/csrf')
out=open(sys.argv[3] if len(sys.argv)>3 else 'result.jsonl','w')
for kind,(piva,rs,sito,citta,prov,li) in sample:
    t=time.time()
    try: r=post('/api/diagnostica/linkedin-pagina',{'ragioneSociale':rs,'sito':sito or '','citta':citta or '','provincia':prov or ''})
    except Exception as e: r={'ok':False,'err':str(e)}
    rec={'kind':kind,'piva':piva,'rs':rs,'sito':sito,'citta':citta,'truth':slug(li) if kind!='neg' else '', 'r':r}
    out.write(json.dumps(rec,ensure_ascii=False)+'\n'); out.flush()
    b=r.get('best') or {}
    print(kind,'|',rs[:30],'| truth',rec['truth'][:25],'| got',slug(b.get('url',''))[:25],b.get('confidenza'),'|',r.get('status'),round(time.time()-t),'s',flush=True)
