import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import {
  AlertTriangle,
  DatabaseBackup,
  Download,
  RotateCcw,
  Trash2,
} from 'lucide-react'
import { toast } from 'sonner'
import { api, errorMessage } from '@/lib/api'
import { formatDataOra, formatNumero } from '@/lib/format'
import { cn } from '@/lib/utils'
import { Alert, AlertDescription, AlertTitle } from '@/components/ui/alert'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import {
  Card,
  CardContent,
  CardDescription,
  CardHeader,
  CardTitle,
} from '@/components/ui/card'
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from '@/components/ui/dialog'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from '@/components/ui/table'
import { Main } from '@/components/layout/main'
import { PageHeader, PageTitle } from '@/components/layout/page-header'

type FileDb = {
  nome: string
  cartella: string
  dimensione: number
  modificatoIl: string
  inUso: boolean
  valido: boolean
  migrazione: string | null
  aziende: number | null
  errore: string | null
}

type Stato = {
  database: string
  dimensione: number
  cartellaDati: string
  attivitaInCorso: boolean
  conferme: { ripristino: string; azzeramento: string }
  conteggi: {
    aziende: number
    contatti: number
    attivita: number
    proposte: number
    storico: number
    lottiImport: number
  }
  file: FileDb[]
  backupCreati: number
}

function dimensione(byte: number) {
  if (byte < 1024) return `${byte} B`
  if (byte < 1024 * 1024) return `${(byte / 1024).toFixed(0)} KB`
  if (byte < 1024 * 1024 * 1024)
    return `${(byte / (1024 * 1024)).toFixed(1)} MB`
  return `${(byte / (1024 * 1024 * 1024)).toFixed(2)} GB`
}

function useStato() {
  return useQuery({
    queryKey: ['danger'],
    queryFn: async () => (await api.get<Stato>('/admin/danger')).data,
  })
}

export function DangerZonePage() {
  const qc = useQueryClient()
  const { data: stato } = useStato()
  const [daRipristinare, setDaRipristinare] = useState<FileDb | null>(null)
  const [azzeramento, setAzzeramento] = useState(false)
  const [esito, setEsito] = useState<{
    operazione: string
    backup: string
  } | null>(null)

  const backup = useMutation({
    mutationFn: async () => (await api.post('/admin/danger/backup')).data,
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['danger'] })
      toast.success('Backup creato')
    },
    onError: (e) => toast.error(errorMessage(e)),
  })

  return (
    <>
      <PageHeader />
      <Main className='grid gap-4 [&>*]:min-w-0'>
        <PageTitle
          title='Danger Zone'
          desc='Backup, ripristino e azzeramento del database. Sono operazioni irreversibili: ognuna chiede una conferma scritta e, prima di toccare i dati, salva un backup di sicurezza.'
        />

        {stato?.attivitaInCorso && (
          <Alert variant='destructive'>
            <AlertTriangle />
            <AlertTitle>Ci sono job in corso</AlertTitle>
            <AlertDescription>
              Ripristino e azzeramento sono bloccati finché i job non sono
              finiti o annullati (si fermano da Jobs).
            </AlertDescription>
          </Alert>
        )}

        <div className='grid gap-4 md:grid-cols-2'>
          <Card>
            <CardHeader>
              <CardTitle>
                <h2>Database</h2>
              </CardTitle>
              <CardDescription>
                Un solo file SQLite, dentro il volume persistente.
              </CardDescription>
            </CardHeader>
            <CardContent className='grid gap-2 text-sm'>
              <p className='font-mono'>
                {stato?.database} · {stato ? dimensione(stato.dimensione) : '—'}
              </p>
              <p className='break-all text-muted-foreground'>
                {stato?.cartellaDati}
              </p>
              <dl className='mt-2 grid grid-cols-2 gap-x-6 gap-y-1 sm:grid-cols-3'>
                <Voce nome='Aziende' valore={stato?.conteggi.aziende} />
                <Voce nome='Contatti' valore={stato?.conteggi.contatti} />
                <Voce nome='Attività' valore={stato?.conteggi.attivita} />
                <Voce nome='Proposte' valore={stato?.conteggi.proposte} />
                <Voce nome='Storico' valore={stato?.conteggi.storico} />
                <Voce
                  nome='Lotti import'
                  valore={stato?.conteggi.lottiImport}
                />
              </dl>
            </CardContent>
          </Card>

          <Card>
            <CardHeader>
              <CardTitle>
                <h2>Export dati</h2>
              </CardTitle>
              <CardDescription>
                Scarica un foglio Excel già compatibile con l&apos;import.
              </CardDescription>
            </CardHeader>
            <CardContent className='grid content-start gap-3 text-sm'>
              <p className='text-muted-foreground'>
                Include le Aziende e i dati del Contatto principale nel formato
                <code className='ms-1 font-mono'>Tutte le aziende</code>. Il
                file può essere modificato e caricato di nuovo dal wizard di
                import.
              </p>
              <Button variant='outline' className='w-fit' asChild>
                <a href='/api/admin/danger/export' download>
                  <Download />
                  Esporta per import
                </a>
              </Button>
            </CardContent>
          </Card>

          <Card>
            <CardHeader>
              <CardTitle>
                <h2>Azzeramento</h2>
              </CardTitle>
              <CardDescription>
                Riporta il CRM a vuoto, senza toccare utenti e configurazione.
              </CardDescription>
            </CardHeader>
            <CardContent className='grid content-start gap-3 text-sm'>
              <p className='text-muted-foreground'>
                Cancella{' '}
                <strong>
                  Aziende, Contatti, opportunità, lead, record degli oggetti
                  custom e loro collegamenti, storico, proposte, attività e
                  lotti di import
                </strong>
                ; le chiavi CRM ripartono da{' '}
                <code className='font-mono'>A-000001</code>.
              </p>
              <p className='text-muted-foreground'>
                Restano utenti, qualifiche, tipi di chiave esterna, campi custom
                e calcolati, definizioni di oggetti e relazioni, viste,
                pianificazioni, modelli di import, impostazioni e le prove GDPR
                (consensi ed esclusioni).
              </p>
              <Button
                variant='destructive'
                className='w-fit'
                onClick={() => setAzzeramento(true)}
                disabled={stato?.attivitaInCorso}
              >
                <Trash2 />
                Azzera i dati
              </Button>
            </CardContent>
          </Card>
        </div>

        <Card>
          <CardHeader className='flex flex-row items-start justify-between gap-4'>
            <div className='grid gap-1.5'>
              <CardTitle>
                <h2>Backup e ripristino</h2>
              </CardTitle>
              <CardDescription>
                I backup finiscono in{' '}
                <code className='font-mono'>data/backup</code> e restano nel
                volume. Un file <code className='font-mono'>.db</code> messo a
                mano in <code className='font-mono'>data</code> o in{' '}
                <code className='font-mono'>data/backup</code> compare qui e si
                può ripristinare.
              </CardDescription>
            </div>
            <Button onClick={() => backup.mutate()} disabled={backup.isPending}>
              <DatabaseBackup />
              Crea backup
            </Button>
          </CardHeader>
          <CardContent>
            <div className='rounded-md border'>
              <Table>
                <TableHeader>
                  <TableRow>
                    <TableHead scope='col'>File</TableHead>
                    <TableHead scope='col'>Dimensione</TableHead>
                    <TableHead scope='col'>Modificato</TableHead>
                    <TableHead scope='col'>Contenuto</TableHead>
                    <TableHead scope='col'>
                      <span className='sr-only'>Azioni</span>
                    </TableHead>
                  </TableRow>
                </TableHeader>
                <TableBody>
                  {(stato?.file ?? []).map((f) => (
                    <TableRow key={`${f.cartella}/${f.nome}`}>
                      <TableCell className='font-mono text-sm'>
                        {f.nome}
                        {f.cartella === 'backup' && (
                          <span className='ms-2 text-xs text-muted-foreground'>
                            backup
                          </span>
                        )}
                        {f.inUso && (
                          <Badge variant='secondary' className='ms-2'>
                            in uso
                          </Badge>
                        )}
                      </TableCell>
                      <TableCell className='tabular-nums'>
                        {dimensione(f.dimensione)}
                      </TableCell>
                      <TableCell className='whitespace-nowrap'>
                        {formatDataOra(f.modificatoIl)}
                      </TableCell>
                      <TableCell className='text-sm'>
                        {f.valido ? (
                          <span className='text-muted-foreground'>
                            {formatNumero(f.aziende ?? 0)} aziende
                            {f.migrazione && (
                              <span className='ms-2 font-mono text-xs'>
                                {f.migrazione.slice(0, 8)}
                              </span>
                            )}
                          </span>
                        ) : (
                          <span className='text-destructive'>{f.errore}</span>
                        )}
                      </TableCell>
                      <TableCell className='text-end whitespace-nowrap'>
                        <Button variant='ghost' size='sm' asChild>
                          <a
                            href={`/api/admin/danger/file/${encodeURIComponent(f.nome)}`}
                            download
                          >
                            <Download />
                            <span className='sr-only'>Scarica {f.nome}</span>
                          </a>
                        </Button>
                        <Button
                          variant='ghost'
                          size='sm'
                          disabled={
                            !f.valido || f.inUso || stato?.attivitaInCorso
                          }
                          onClick={() => setDaRipristinare(f)}
                          aria-label={`Ripristina ${f.nome}`}
                        >
                          <RotateCcw />
                        </Button>
                      </TableCell>
                    </TableRow>
                  ))}
                  {(stato?.file ?? []).length === 0 && (
                    <TableRow>
                      <TableCell
                        colSpan={5}
                        className='text-center text-muted-foreground'
                      >
                        Nessun file: il primo si crea con «Crea backup».
                      </TableCell>
                    </TableRow>
                  )}
                </TableBody>
              </Table>
            </div>
          </CardContent>
        </Card>
      </Main>
      {daRipristinare && (
        <DialogRipristino
          file={daRipristinare}
          conferma={stato?.conferme.ripristino ?? 'RIPRISTINA'}
          onEsito={(b) =>
            setEsito({ operazione: 'Database ripristinato', backup: b })
          }
          onClose={() => setDaRipristinare(null)}
        />
      )}
      {azzeramento && (
        <DialogAzzeramento
          conferma={stato?.conferme.azzeramento ?? 'AZZERA'}
          onEsito={(b) =>
            setEsito({ operazione: 'Database azzerato', backup: b })
          }
          onClose={() => setAzzeramento(false)}
        />
      )}
      {esito && (
        <EsitoOperazione
          operazione={esito.operazione}
          backup={esito.backup}
          onChiudi={() => setEsito(null)}
        />
      )}
    </>
  )
}

function Voce({ nome, valore }: { nome: string; valore: number | undefined }) {
  return (
    <div>
      <dt className='text-xs text-muted-foreground'>{nome}</dt>
      <dd className='tabular-nums'>
        {valore === undefined ? '—' : formatNumero(valore)}
      </dd>
    </div>
  )
}

/**
 * Dopo un ripristino o un azzeramento tutto quello che c'è in cache non vale più: si mostra l'esito (con il nome
 * del backup di sicurezza) e si ricarica l'app solo quando l'Admin ha letto.
 */
function EsitoOperazione({
  operazione,
  backup,
  onChiudi,
}: {
  operazione: string
  backup: string
  onChiudi: () => void
}) {
  const qc = useQueryClient()
  return (
    <Dialog open onOpenChange={(o) => !o && onChiudi()}>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>{operazione}</DialogTitle>
          <DialogDescription>
            Fatto. Prima di procedere è stato salvato il backup di sicurezza{' '}
            <span className='font-mono'>{backup}</span>, nell'elenco qui sotto.
          </DialogDescription>
        </DialogHeader>
        <DialogFooter className='gap-2'>
          <Button variant='outline' asChild>
            <a
              href={`/api/admin/danger/file/${encodeURIComponent(backup)}`}
              download
            >
              <Download />
              Scarica il backup
            </a>
          </Button>
          <Button
            onClick={() => {
              qc.clear()
              window.location.reload()
            }}
          >
            Ricarica l'applicazione
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}

function DialogRipristino({
  file,
  conferma,
  onEsito,
  onClose,
}: {
  file: FileDb
  conferma: string
  onEsito: (backup: string) => void
  onClose: () => void
}) {
  const [scritto, setScritto] = useState('')
  const m = useMutation({
    mutationFn: async () =>
      (
        await api.post<{ backupDiSicurezza: string }>(
          '/admin/danger/ripristina',
          { nome: file.nome, conferma: scritto }
        )
      ).data,
    onSuccess: (r) => {
      onClose()
      onEsito(r.backupDiSicurezza)
    },
    onError: (e) => toast.error(errorMessage(e)),
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>Ripristinare il database?</DialogTitle>
          <DialogDescription>
            Il database in uso viene sostituito con{' '}
            <span className='font-mono'>{file.nome}</span> (
            {formatNumero(file.aziende ?? 0)} aziende). Quello attuale viene
            salvato prima in un backup «pre-ripristino»: se qualcosa non torna,
            si ripristina quello.
          </DialogDescription>
        </DialogHeader>
        <div className='grid gap-2'>
          <Label htmlFor='conf-ripristino'>
            Scrivi <span className='font-mono'>{conferma}</span> per confermare
          </Label>
          <Input
            id='conf-ripristino'
            value={scritto}
            onChange={(e) => setScritto(e.target.value)}
            autoComplete='off'
          />
        </div>
        <DialogFooter>
          <Button variant='outline' onClick={onClose}>
            Annulla
          </Button>
          <Button
            variant='destructive'
            disabled={scritto !== conferma || m.isPending}
            onClick={() => m.mutate()}
          >
            <RotateCcw />
            Ripristina
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}

function DialogAzzeramento({
  conferma,
  onEsito,
  onClose,
}: {
  conferma: string
  onEsito: (backup: string) => void
  onClose: () => void
}) {
  const [scritto, setScritto] = useState('')
  const m = useMutation({
    mutationFn: async () =>
      (
        await api.post<{ backupDiSicurezza: string }>('/admin/danger/azzera', {
          conferma: scritto,
        })
      ).data,
    onSuccess: (r) => {
      onClose()
      onEsito(r.backupDiSicurezza)
    },
    onError: (e) => toast.error(errorMessage(e)),
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>Azzerare il database?</DialogTitle>
          <DialogDescription>
            Vengono cancellati aziende, contatti, opportunità, lead, record
            degli oggetti custom e loro collegamenti, storico, proposte,
            attività e lotti di import. Utenti, qualifiche, campi, definizioni,
            viste, pianificazioni, impostazioni e prove GDPR restano. Prima di
            procedere viene creato un backup «pre-azzeramento».
          </DialogDescription>
        </DialogHeader>
        <div className={cn('grid gap-2')}>
          <Label htmlFor='conf-azzeramento'>
            Scrivi <span className='font-mono'>{conferma}</span> per confermare
          </Label>
          <Input
            id='conf-azzeramento'
            value={scritto}
            onChange={(e) => setScritto(e.target.value)}
            autoComplete='off'
          />
        </div>
        <DialogFooter>
          <Button variant='outline' onClick={onClose}>
            Annulla
          </Button>
          <Button
            variant='destructive'
            disabled={scritto !== conferma || m.isPending}
            onClick={() => m.mutate()}
          >
            <Trash2 />
            Azzera
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}
