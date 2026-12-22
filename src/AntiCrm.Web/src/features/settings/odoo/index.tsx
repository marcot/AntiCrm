import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { AlertTriangle, Plus, Trash2 } from 'lucide-react'
import { toast } from 'sonner'
import { api, errorMessage } from '@/lib/api'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from '@/components/ui/select'
import { Switch } from '@/components/ui/switch'
import {
  SORGENTI_ODOO,
  type CampoOdoo,
  type ConfigOdoo,
  type EntitaOdoo,
  type MappaCampoOdoo,
} from '@/features/odoo/api'
import { ContentSection } from '../components/content-section'
import { avvisiMappature } from './avvisi'

const campoVuoto: CampoOdoo = { etichetta: '', campo: '', resa: 'testo' }
const mappaVuota: MappaCampoOdoo = {
  entita: 'azienda',
  sorgente: 'ragioneSociale',
  destinazione: 'name',
}
const MAX_MAPPATURE = 20
const VALORE_FISSO = '__valore_fisso__'

export function SettingsOdoo() {
  return (
    <ContentSection
      title='Odoo'
      desc="Collega AntiCRM a un'istanza Odoo (online o self-hosted). Nella scheda azienda il partner si cerca per Partita IVA. Ogni utente usa la propria chiave API: il Prova connessione qui usa la tua."
    >
      <ConfigurazioneOdoo />
    </ContentSection>
  )
}

function ConfigurazioneOdoo() {
  const { data } = useQuery({
    queryKey: ['odoo', 'config'],
    queryFn: async () => (await api.get<ConfigOdoo>('/admin/odoo')).data,
  })
  // Il form si monta sulla configurazione caricata: dopo ogni salvataggio riparte dai valori appena salvati.
  return data ? <FormOdoo key={JSON.stringify(data)} iniziale={data} /> : null
}

function FormOdoo({ iniziale }: { iniziale: ConfigOdoo }) {
  const qc = useQueryClient()
  const [url, setUrl] = useState(iniziale.url ?? '')
  const [database, setDatabase] = useState(iniziale.database ?? '')
  const [campi, setCampi] = useState<CampoOdoo[]>(iniziale.campi)
  const [mostra, setMostra] = useState(iniziale.mostraNellaScheda)
  const [scrittura, setScrittura] = useState(iniziale.scritturaAbilitata)
  const [mappature, setMappature] = useState<MappaCampoOdoo[]>(
    iniziale.mappature
  )
  const [problemi, setProblemi] = useState<string[] | null>(null)
  // Calcolati sul form, non sul salvato: l'avviso sparisce mentre si aggiunge la mappatura mancante.
  const avvisi = avvisiMappature(scrittura, mappature)

  const salva = useMutation({
    mutationFn: async () =>
      (
        await api.put<ConfigOdoo>('/admin/odoo', {
          url: url.trim() || null,
          database: database.trim() || null,
          campi,
          mostraNellaScheda: mostra,
          scritturaAbilitata: scrittura,
          mappature,
        })
      ).data,
    onSuccess: (c) => {
      toast.success('Configurazione Odoo salvata')
      qc.setQueryData(['odoo', 'config'], c)
      qc.invalidateQueries({ queryKey: ['odoo', 'azienda'] })
      qc.invalidateQueries({ queryKey: ['odoo', 'persona'] })
    },
    onError: (e) => toast.error(errorMessage(e)),
  })

  const prova = useMutation({
    mutationFn: async () =>
      (
        await api.post<{
          ok: boolean
          messaggio: string
          millisecondi: number
        }>('/admin/odoo/prova')
      ).data,
    onSuccess: (r) => {
      if (r.ok) toast.success(`Odoo: ${r.messaggio} (${r.millisecondi} ms)`)
      else toast.error(`Odoo: ${r.messaggio}`)
    },
    onError: (e) => toast.error(errorMessage(e)),
  })

  // Controlla su Odoo i campi della mappatura salvata (fields_get): esistenza, sola lettura, tipo testuale.
  const verifica = useMutation({
    mutationFn: async () =>
      (await api.post<{ problemi: string[] }>('/admin/odoo/mappature/verifica'))
        .data,
    onSuccess: (r) => {
      setProblemi(r.problemi)
      if (r.problemi.length === 0) toast.success('Mappature valide in Odoo')
    },
    onError: (e) => toast.error(errorMessage(e)),
  })

  function aggiornaMappa(indice: number, parziale: Partial<MappaCampoOdoo>) {
    setMappature((prima) =>
      prima.map((m, i) => (i === indice ? { ...m, ...parziale } : m))
    )
  }

  function aggiornaCampo(indice: number, parziale: Partial<CampoOdoo>) {
    setCampi((prima) =>
      prima.map((c, i) => (i === indice ? { ...c, ...parziale } : c))
    )
  }

  function campiOdooPer(indice: number) {
    const mappa = mappature[indice]
    const disponibili = campi.filter((c) => c.campo.trim().length > 0)
    if (mappa && !disponibili.some((c) => c.campo === mappa.destinazione)) {
      return [
        ...disponibili,
        {
          etichetta: mappa.destinazione,
          campo: mappa.destinazione,
          resa: 'testo' as const,
        },
      ]
    }
    return disponibili
  }

  return (
    <div className='grid max-w-2xl gap-6'>
      <div className='grid gap-4 sm:grid-cols-2'>
        <div className='grid gap-1.5'>
          <Label htmlFor='odoo-url'>Indirizzo</Label>
          <Input
            id='odoo-url'
            placeholder='https://erp.cliente.it'
            value={url}
            onChange={(e) => setUrl(e.target.value)}
          />
        </div>
        <div className='grid gap-1.5'>
          <Label htmlFor='odoo-db'>Database</Label>
          <Input
            id='odoo-db'
            placeholder='odoo_produzione'
            value={database}
            onChange={(e) => setDatabase(e.target.value)}
          />
        </div>
      </div>

      <div className='flex items-start justify-between gap-4'>
        <div className='grid gap-1'>
          <Label htmlFor='odoo-mostra'>Mostra nella scheda azienda</Label>
          <p className='text-xs text-muted-foreground'>
            Sezione «Odoo» in una card propria nella scheda di ogni azienda e di
            ogni contatto. Spenta, nessun utente vede il partner in Odoo e Odoo
            non viene interrogato.
          </p>
        </div>
        <Switch id='odoo-mostra' checked={mostra} onCheckedChange={setMostra} />
      </div>

      <div className='grid gap-3'>
        <div>
          <h4 className='text-sm font-medium'>Campi da mostrare</h4>
          <p className='text-xs text-muted-foreground'>
            Campi di <code>res.partner</code>. «Tipo account» deriva Cliente o
            Fornitore dal partner.
          </p>
        </div>
        {campi.map((c, i) => (
          <div
            key={i}
            className='grid items-end gap-2 sm:grid-cols-[1fr_1fr_12rem_auto]'
          >
            <div className='grid gap-1.5'>
              <Label htmlFor={`odoo-etichetta-${i}`}>Etichetta</Label>
              <Input
                id={`odoo-etichetta-${i}`}
                value={c.etichetta}
                onChange={(e) =>
                  aggiornaCampo(i, { etichetta: e.target.value })
                }
              />
            </div>
            <div className='grid gap-1.5'>
              <Label htmlFor={`odoo-campo-${i}`}>Campo Odoo</Label>
              <Input
                id={`odoo-campo-${i}`}
                placeholder='name'
                value={c.campo}
                disabled={c.resa === 'tipoAccount'}
                onChange={(e) => aggiornaCampo(i, { campo: e.target.value })}
              />
            </div>
            <div className='grid gap-1.5'>
              <Label>Resa</Label>
              <Select
                value={c.resa}
                onValueChange={(v) =>
                  aggiornaCampo(i, {
                    resa: v as CampoOdoo['resa'],
                    campo: v === 'tipoAccount' ? '' : c.campo,
                  })
                }
              >
                <SelectTrigger>
                  <SelectValue />
                </SelectTrigger>
                <SelectContent>
                  <SelectItem value='testo'>Valore del campo</SelectItem>
                  <SelectItem value='tipoAccount'>Tipo account</SelectItem>
                </SelectContent>
              </Select>
            </div>
            <Button
              variant='ghost'
              size='icon'
              aria-label='Rimuovi campo'
              onClick={() => setCampi((p) => p.filter((_, j) => j !== i))}
            >
              <Trash2 />
            </Button>
          </div>
        ))}
        <div>
          <Button
            variant='outline'
            size='sm'
            onClick={() => setCampi((p) => [...p, { ...campoVuoto }])}
            disabled={campi.length >= 10}
          >
            <Plus />
            Aggiungi campo
          </Button>
        </div>
      </div>

      <div className='grid gap-4'>
        <div className='flex items-start justify-between gap-4'>
          <div className='grid gap-1'>
            <Label htmlFor='odoo-scrittura'>Scrittura verso Odoo</Label>
            <p className='text-xs text-muted-foreground'>
              Gli utenti con diritto di modifica sul record possono aggiornare
              il partner in Odoo o crearlo, scegliendo i campi dal confronto.
              Richiede una chiave API con diritti di scrittura. Spenta, nessuno
              scrive su Odoo.
            </p>
          </div>
          <Switch
            id='odoo-scrittura'
            checked={scrittura}
            onCheckedChange={setScrittura}
          />
        </div>

        {avvisi.length > 0 && (
          <div
            role='alert'
            className='grid gap-1 rounded-md border border-amber-500/50 bg-amber-500/10 p-3 text-sm'
          >
            {avvisi.map((a) => (
              <p key={a} className='flex items-start gap-2'>
                <AlertTriangle
                  className='mt-0.5 size-4 shrink-0 text-amber-600'
                  aria-hidden
                />
                {a}
              </p>
            ))}
          </div>
        )}

        <div className='grid gap-3'>
          <div>
            <h4 className='text-sm font-medium'>Campi scritti verso Odoo</h4>
            <p className='text-xs text-muted-foreground'>
              Campo AntiCRM e campo di <code>res.partner</code> in cui viene
              scritto. Campi chiave (P.IVA, email) e di sistema non si possono
              scrivere.
            </p>
          </div>
          <div className='grid gap-2 rounded-md border p-3 text-sm'>
            <p className='font-medium'>
              Valori applicati automaticamente alla creazione
            </p>
            <div className='grid gap-1 text-muted-foreground'>
              <div>
                <span className='font-medium text-foreground'>
                  Account Type
                </span>{' '}
                → <code>account_type_ids</code> = Partner
              </div>
              <div>
                <span className='font-medium text-foreground'>Etichetta</span> →{' '}
                <code>category_id</code> = OiERRE
              </div>
              <div>
                <span className='font-medium text-foreground'>
                  P.IVA azienda
                </span>{' '}
                → <code>vat</code> con prefisso IT
              </div>
              <div>
                <span className='font-medium text-foreground'>
                  Fonte contatto
                </span>{' '}
                → <code>x_studio_source</code> = Mass mailing (azienda e
                contatti)
              </div>
              <div>
                <span className='font-medium text-foreground'>
                  Note azienda
                </span>{' '}
                → <code>comment</code> = Note, Descrizione servizi, Competenze
                data e database, se valorizzati: alla creazione e, in coda alle
                note esistenti, con «Aggiorna in Odoo». Per le aziende il campo
                non si può mappare
              </div>
              <div>
                <span className='font-medium text-foreground'>
                  Contatto principale
                </span>{' '}
                → creato come persona sotto l&apos;azienda se non è già in Odoo;
                se c&apos;è già, l&apos;aggiornamento ne confronta nome, email,
                telefono e ruolo
              </div>
            </div>
          </div>
          {mappature.map((m, i) => (
            <div
              key={i}
              className='grid items-end gap-2 sm:grid-cols-[8rem_1fr_1fr_auto]'
            >
              <div className='grid gap-1.5'>
                <Label>Entità</Label>
                <Select
                  value={m.entita}
                  onValueChange={(v) => {
                    const entita = v as EntitaOdoo
                    aggiornaMappa(i, {
                      entita,
                      sorgente: SORGENTI_ODOO[entita][0].chiave,
                    })
                  }}
                >
                  <SelectTrigger>
                    <SelectValue />
                  </SelectTrigger>
                  <SelectContent>
                    <SelectItem value='azienda'>Azienda</SelectItem>
                    <SelectItem value='contatto'>Contatto</SelectItem>
                  </SelectContent>
                </Select>
              </div>
              <div className='grid gap-1.5'>
                <Label>Campo AntiCRM / valore fisso</Label>
                <Select
                  value={m.sorgente === '' ? VALORE_FISSO : m.sorgente}
                  onValueChange={(v) =>
                    aggiornaMappa(i, {
                      sorgente: v === VALORE_FISSO ? '' : v,
                      valoreFisso:
                        v === VALORE_FISSO ? (m.valoreFisso ?? '') : null,
                    })
                  }
                >
                  <SelectTrigger>
                    <SelectValue />
                  </SelectTrigger>
                  <SelectContent>
                    {SORGENTI_ODOO[m.entita].map((s) => (
                      <SelectItem key={s.chiave} value={s.chiave}>
                        {s.etichetta}
                      </SelectItem>
                    ))}
                    <SelectItem value={VALORE_FISSO}>Valore fisso</SelectItem>
                  </SelectContent>
                </Select>
                {m.sorgente === '' && (
                  <Input
                    aria-label={`Valore fisso ${i + 1}`}
                    placeholder='es. Mass mailing'
                    value={m.valoreFisso ?? ''}
                    onChange={(e) =>
                      aggiornaMappa(i, { valoreFisso: e.target.value })
                    }
                  />
                )}
              </div>
              <div className='grid gap-1.5'>
                <Label>Campo Odoo</Label>
                <Select
                  value={m.destinazione}
                  onValueChange={(v) => aggiornaMappa(i, { destinazione: v })}
                >
                  <SelectTrigger>
                    <SelectValue placeholder='Seleziona campo' />
                  </SelectTrigger>
                  <SelectContent>
                    {campiOdooPer(i).map((c) => (
                      <SelectItem key={c.campo} value={c.campo}>
                        {c.etichetta} ({c.campo})
                      </SelectItem>
                    ))}
                  </SelectContent>
                </Select>
              </div>
              <Button
                variant='ghost'
                size='icon'
                aria-label='Rimuovi scrittura'
                onClick={() => setMappature((p) => p.filter((_, j) => j !== i))}
              >
                <Trash2 />
              </Button>
            </div>
          ))}
          <div className='flex flex-wrap gap-2'>
            <Button
              variant='outline'
              size='sm'
              onClick={() => setMappature((p) => [...p, { ...mappaVuota }])}
              disabled={mappature.length >= MAX_MAPPATURE}
            >
              <Plus />
              Aggiungi campo
            </Button>
            <Button
              variant='outline'
              size='sm'
              onClick={() => verifica.mutate()}
              disabled={
                verifica.isPending ||
                !iniziale.configurata ||
                iniziale.mappature.length === 0
              }
            >
              Verifica campi in Odoo
            </Button>
          </div>
          {problemi && problemi.length > 0 && (
            <ul className='grid gap-1 text-sm text-destructive'>
              {problemi.map((p) => (
                <li key={p}>{p}</li>
              ))}
            </ul>
          )}
          <p className='text-xs text-muted-foreground'>
            La verifica controlla le mappature salvate: salva prima le
            modifiche.
          </p>
        </div>
      </div>

      <div className='flex flex-wrap gap-2'>
        <Button onClick={() => salva.mutate()} disabled={salva.isPending}>
          Salva
        </Button>
        <Button
          variant='outline'
          onClick={() => prova.mutate()}
          disabled={prova.isPending || !iniziale.configurata}
        >
          Prova connessione
        </Button>
      </div>
    </div>
  )
}
