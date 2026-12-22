import { useState } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { AlertTriangle } from 'lucide-react'
import { toast } from 'sonner'
import { api, errorMessage } from '@/lib/api'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Checkbox } from '@/components/ui/checkbox'
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from '@/components/ui/dialog'
import { Skeleton } from '@/components/ui/skeleton'
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from '@/components/ui/table'
import {
  useConfrontoOdoo,
  type EntitaOdoo,
  type EsitoRiga,
  type RigaConfronto,
} from './api'
import {
  campiPredefiniti,
  etichettaInvio,
  messaggioEsito,
  puoCreare,
  righeCheCancellano,
} from './confronto'

const ETICHETTA_ESITO: Record<EsitoRiga, string> = {
  uguale: 'Uguale',
  diverso: 'Diverso',
  vuotoInAntiCrm: 'Vuoto in AntiCRM',
  nuovo: 'Nuovo',
}

/** Le scelte dell'utente valgono per il confronto su cui sono state fatte: uno nuovo riparte dai predefiniti. */
type Selezione = { confronto: unknown; campi: Set<string> } | null

function useSelezione(confronto: unknown, righe: RigaConfronto[] | undefined) {
  const [modifiche, setModifiche] = useState<Selezione>(null)
  const campi =
    modifiche && modifiche.confronto === confronto
      ? modifiche.campi
      : new Set(righe ? campiPredefiniti(righe) : [])
  const setCampi = (nuovi: Set<string>) =>
    setModifiche({ confronto, campi: nuovi })
  return [campi, setCampi] as const
}

/**
 * Confronto tra AntiCRM e Odoo prima di scrivere: si legge Odoo, si confrontano i campi mappati e
 * l'utente sceglie quali scrivere. Le righe che svuoterebbero un campo in Odoo non sono selezionate di default.
 * Per l'azienda il dialog propone anche le note e il Contatto principale: crearlo se manca in Odoo, aggiornarlo
 * se c'è già.
 */
export function ConfrontoOdooDialog({
  entita,
  id,
  aperto,
  onOpenChange,
}: {
  entita: EntitaOdoo
  id: number
  aperto: boolean
  onOpenChange: (aperto: boolean) => void
}) {
  const qc = useQueryClient()
  // Lo stato riparte dai predefiniti a ogni apertura: la sezione monta il dialog solo quando è aperto.
  const [partnerId, setPartnerId] = useState<number | undefined>(undefined)
  // null = la scelta predefinita: il Contatto principale si crea, se c'è e non è già in Odoo.
  const [sceltaContatto, setSceltaContatto] = useState<boolean | null>(null)
  // null = la scelta predefinita: le note si aggiungono, se il partner non le ha già.
  const [sceltaNote, setSceltaNote] = useState<boolean | null>(null)
  const { data, isPending, isFetching, error, refetch } = useConfrontoOdoo(
    entita,
    id,
    partnerId,
    aperto
  )
  const [campi, setCampi] = useSelezione(data, data?.righe)
  const contattoInOdoo = data?.contattoInOdoo ?? null
  const [campiContatto, setCampiContatto] = useSelezione(
    data,
    contattoInOdoo?.righe
  )

  const creazione = data?.modo === 'crea'
  const contattoProponibile =
    entita === 'azienda' &&
    data !== undefined &&
    data.modo !== 'scelta' &&
    !!data.contattoPrincipale &&
    !data.contattoPrincipaleInOdoo
  const creaContattoPrincipale = contattoProponibile && (sceltaContatto ?? true)
  // In creazione le note entrano sempre nel partner nuovo; in aggiornamento sono una scelta.
  const noteProponibili =
    entita === 'azienda' &&
    data?.modo === 'aggiorna' &&
    !!data.note &&
    !data.noteInOdoo
  const scriviNote = noteProponibili && (sceltaNote ?? true)
  const aggiornaContatto = contattoInOdoo !== null && campiContatto.size > 0

  const percorso = entita === 'azienda' ? 'aziende' : 'contatti'
  const aggiorna = useMutation({
    mutationFn: async () =>
      (
        await api.post<{
          creato: boolean
          scritti: number
          contattoCreato: number | null
          noteScritte: boolean
          contattoAggiornato: number
        }>(`/${percorso}/${id}/odoo/aggiorna`, {
          partnerId: data?.partnerId ?? null,
          writeDate: data?.writeDate ?? null,
          campi: [...campi],
          creaContattoPrincipale,
          scriviNote,
          campiContatto: aggiornaContatto ? [...campiContatto] : [],
          contattoWriteDate: contattoInOdoo?.writeDate ?? null,
        })
      ).data,
    onSuccess: (r) => {
      toast.success(messaggioEsito(r))
      qc.invalidateQueries({ queryKey: ['odoo'] })
      qc.invalidateQueries({ queryKey: ['storico'] })
      onOpenChange(false)
    },
    onError: (e) => {
      toast.error(errorMessage(e))
      // Dopo un conflitto il confronto è vecchio: si rilegge Odoo prima di riprovare.
      qc.invalidateQueries({ queryKey: ['odoo', 'confronto'] })
    },
  })

  const selezionati = [...campi]
  const righeTabella = data?.righe ?? []
  const cancellano = [
    ...righeCheCancellano(righeTabella),
    ...righeCheCancellano(contattoInOdoo?.righe ?? []),
  ]
  const inviabile =
    (campi.size > 0 ||
      (!creazione &&
        (creaContattoPrincipale || scriviNote || aggiornaContatto))) &&
    (!creazione || puoCreare(selezionati)) &&
    !aggiorna.isPending

  return (
    <Dialog open={aperto} onOpenChange={onOpenChange}>
      <DialogContent className='max-h-[90vh] max-w-3xl overflow-y-auto'>
        <DialogHeader>
          <DialogTitle>
            {creazione ? 'Crea in Odoo' : 'Aggiorna in Odoo'}
          </DialogTitle>
          <DialogDescription>
            Confronta i campi di AntiCRM con quelli del partner in Odoo, poi
            scegli cosa scrivere.
          </DialogDescription>
        </DialogHeader>

        {(isPending || isFetching) && !data && (
          <div className='grid gap-2' aria-busy='true'>
            <Skeleton className='h-4 w-full' />
            <Skeleton className='h-4 w-5/6' />
          </div>
        )}

        {error && (
          <div className='flex flex-wrap items-center gap-3 text-sm'>
            <p className='text-destructive'>{errorMessage(error)}</p>
            <Button variant='outline' size='sm' onClick={() => refetch()}>
              Riprova
            </Button>
          </div>
        )}

        {data?.modo === 'scelta' && (
          <div className='grid gap-3'>
            <p className='text-sm'>
              Odoo ha più partner con questa chiave. Scegli quello da
              aggiornare:
            </p>
            <ul className='grid gap-2'>
              {data.candidati.map((c) => (
                <li key={c.id}>
                  <Button
                    variant='outline'
                    className='h-auto w-full justify-start py-2 text-left'
                    onClick={() => setPartnerId(c.id)}
                  >
                    <span className='grid'>
                      <span>{c.nome ?? `Partner #${c.id}`}</span>
                      <span className='text-xs text-muted-foreground'>
                        {[c.email, c.vat].filter(Boolean).join(' · ') ||
                          `#${c.id}`}
                      </span>
                    </span>
                  </Button>
                </li>
              ))}
            </ul>
          </div>
        )}

        {data && data.modo !== 'scelta' && (
          <div className='grid gap-3'>
            {partnerId !== undefined && (
              <Button
                variant='link'
                className='h-auto justify-start p-0 text-sm'
                onClick={() => setPartnerId(undefined)}
              >
                Scegli un altro partner
              </Button>
            )}

            {cancellano.length > 0 && (
              <p className='flex items-center gap-2 text-sm text-muted-foreground'>
                <AlertTriangle className='size-4' aria-hidden />
                {cancellano.length === 1
                  ? '1 campo è vuoto in AntiCRM: selezionandolo, Odoo perde il suo valore.'
                  : `${cancellano.length} campi sono vuoti in AntiCRM: selezionandoli, Odoo perde il loro valore.`}
              </p>
            )}

            <TabellaConfronto
              righe={righeTabella}
              campi={campi}
              onChange={setCampi}
              descrizione='in Odoo'
            />

            {creazione && data.note && (
              <div className='grid gap-1 rounded-md border p-3 text-sm'>
                <p className='font-medium'>
                  Note del partner{' '}
                  <span className='font-mono text-xs text-muted-foreground'>
                    comment
                  </span>
                </p>
                <p className='whitespace-pre-line text-muted-foreground'>
                  {data.note}
                </p>
              </div>
            )}

            {noteProponibili && data.note && (
              <div className='grid gap-2 rounded-md border p-3 text-sm'>
                <label className='flex items-start gap-2'>
                  <Checkbox
                    checked={scriviNote}
                    onCheckedChange={(on) => setSceltaNote(on === true)}
                    aria-label='Aggiungi le note di AntiCRM al partner'
                  />
                  <span>
                    Aggiungi le note di AntiCRM in coda a quelle del partner{' '}
                    <span className='font-mono text-xs text-muted-foreground'>
                      comment
                    </span>
                  </span>
                </label>
                <p className='pl-6 whitespace-pre-line text-muted-foreground'>
                  {data.note}
                </p>
              </div>
            )}

            {entita === 'azienda' &&
              data.modo === 'aggiorna' &&
              data.note &&
              data.noteInOdoo && (
                <p className='text-sm text-muted-foreground'>
                  Le note di AntiCRM sono già nel partner in Odoo.
                </p>
              )}

            {contattoProponibile && data.contattoPrincipale && (
              <label className='flex items-start gap-2 text-sm'>
                <Checkbox
                  checked={creaContattoPrincipale}
                  onCheckedChange={(on) => setSceltaContatto(on === true)}
                  aria-label='Crea anche il Contatto principale'
                />
                <span>
                  {creazione
                    ? 'Crea anche il Contatto principale di AntiCRM'
                    : 'Crea in Odoo il Contatto principale di AntiCRM, sotto questo partner'}
                  <span className='block text-xs text-muted-foreground'>
                    {data.contattoPrincipale.nome}
                    {data.contattoPrincipale.email
                      ? ` · ${data.contattoPrincipale.email}`
                      : ''}
                  </span>
                </span>
              </label>
            )}

            {contattoInOdoo?.altraAzienda && data.contattoPrincipale && (
              <p className='flex items-start gap-2 text-sm text-muted-foreground'>
                <AlertTriangle className='mt-0.5 size-4 shrink-0' aria-hidden />
                Il Contatto principale ({data.contattoPrincipale.nome}) è in
                Odoo sotto un&apos;altra azienda, «{contattoInOdoo.altraAzienda}
                »: da qui non viene modificato.
              </p>
            )}

            {contattoInOdoo &&
              !contattoInOdoo.altraAzienda &&
              contattoInOdoo.righe.length > 0 &&
              data.contattoPrincipale && (
                <div className='grid gap-2'>
                  <p className='text-sm font-medium'>
                    Contatto principale in Odoo ({data.contattoPrincipale.nome})
                  </p>
                  <TabellaConfronto
                    righe={contattoInOdoo.righe}
                    campi={campiContatto}
                    onChange={setCampiContatto}
                    descrizione='nel contatto principale in Odoo'
                  />
                </div>
              )}

            {entita === 'azienda' &&
              data.contattoPrincipale &&
              data.contattoPrincipaleInOdoo &&
              !contattoInOdoo && (
                <p className='text-sm text-muted-foreground'>
                  Il Contatto principale ({data.contattoPrincipale.nome}) è già
                  in Odoo.
                </p>
              )}

            {creazione && !puoCreare(selezionati) && (
              <p className='text-sm text-destructive'>
                Per creare il partner serve il Nome: selezionalo nella tabella.
              </p>
            )}
          </div>
        )}

        <DialogFooter>
          <Button variant='outline' onClick={() => onOpenChange(false)}>
            Annulla
          </Button>
          {data && data.modo !== 'scelta' && (
            <Button onClick={() => aggiorna.mutate()} disabled={!inviabile}>
              {etichettaInvio({
                creazione,
                campi: campi.size,
                creaContatto: creaContattoPrincipale,
                note: scriviNote,
                campiContatto: aggiornaContatto ? campiContatto.size : 0,
              })}
            </Button>
          )}
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}

/** La tabella del confronto con le caselle per scegliere i campi da scrivere. */
function TabellaConfronto({
  righe,
  campi,
  onChange,
  descrizione,
}: {
  righe: RigaConfronto[]
  campi: Set<string>
  onChange: (campi: Set<string>) => void
  /** Dove si scrive, per l'etichetta accessibile delle caselle. */
  descrizione: string
}) {
  function attiva(destinazione: string, on: boolean) {
    const nuovi = new Set(campi)
    if (on) nuovi.add(destinazione)
    else nuovi.delete(destinazione)
    onChange(nuovi)
  }

  return (
    <>
      <div className='flex flex-wrap gap-2'>
        <Button
          variant='outline'
          size='sm'
          onClick={() => onChange(new Set(righe.map((r) => r.destinazione)))}
        >
          Seleziona tutto
        </Button>
        <Button variant='outline' size='sm' onClick={() => onChange(new Set())}>
          Nessuno
        </Button>
      </div>

      <Table>
        <TableHeader>
          <TableRow>
            <TableHead className='w-10' />
            <TableHead>Campo</TableHead>
            <TableHead>In AntiCRM</TableHead>
            <TableHead>In Odoo</TableHead>
            <TableHead>Esito</TableHead>
          </TableRow>
        </TableHeader>
        <TableBody>
          {righe.map((r) => (
            <TableRow key={r.destinazione}>
              <TableCell>
                <Checkbox
                  checked={campi.has(r.destinazione)}
                  onCheckedChange={(on) => attiva(r.destinazione, on === true)}
                  aria-label={`Scrivi ${r.etichetta} ${descrizione}`}
                />
              </TableCell>
              <TableCell>
                {r.etichetta}
                <span className='block font-mono text-xs text-muted-foreground'>
                  {r.destinazione}
                </span>
              </TableCell>
              <TableCell className='break-words'>
                {r.valoreAntiCrm ?? '—'}
              </TableCell>
              <TableCell className='break-words'>
                {r.valoreOdoo ?? '—'}
              </TableCell>
              <TableCell>
                <Badge
                  variant={
                    r.esito === 'vuotoInAntiCrm' ? 'destructive' : 'outline'
                  }
                >
                  {ETICHETTA_ESITO[r.esito]}
                </Badge>
              </TableCell>
            </TableRow>
          ))}
        </TableBody>
      </Table>
    </>
  )
}
