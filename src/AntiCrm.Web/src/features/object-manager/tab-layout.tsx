import { useMemo, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useI18n } from '@/i18n/provider'
import { ArrowDown, ArrowUp, Plus, Trash2 } from 'lucide-react'
import { toast } from 'sonner'
import { api, errorMessage } from '@/lib/api'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from '@/components/ui/select'
import { useCatalogo } from '@/features/entita/catalogo'
import {
  useSezioniAzienda,
  useSezioniContatto,
} from '@/features/entita/definizioni'
import type { RelazioneLayout, SezioneLayout } from '@/features/entita/layout'
import { useRelazioniInEntrata } from '@/features/oggetti/api'
import {
  type OggettoOm,
  type PermessoCampoOm,
  useCampiOm,
  usePermessiCampoOm,
} from './api'

const NESSUNA = '__nessuna__'
/** Valore del selettore «Sposta in» che toglie il campo dal layout. */
const NESSUNA_USCITA = '__altri__'

/** Campo che il layout può disporre: stessa chiave del form (catalogo per gli standard, Developer Name per i custom). */
type CampoLayout = { key: string; label: string; calcolato?: boolean }

/**
 * Layout di pagina di un oggetto (fase 7, punto 4): sezioni con titolo e una o due colonne, campi spostabili tra
 * sezioni. Un campo sta in una sola sezione; quelli non posizionati vanno in «Altri campi» nella scheda. I campi
 * nascosti per il ruolo Utente restano nel layout ma non compaiono a chi legge.
 */
export function TabLayout({ oggetto }: { oggetto: OggettoOm }) {
  const { t } = useI18n()
  const qc = useQueryClient()
  const standard = oggetto.tipo === 'standard'
  const sezioniAzienda = useSezioniAzienda()
  const sezioniContatto = useSezioniContatto()
  const { data: campiOm = [] } = useCampiOm(oggetto.name)
  const { data: catalogoAzienda = [] } = useCatalogo('Azienda')
  const { data: catalogoContatto = [] } = useCatalogo('Contatto')
  const { data: permessi = [] } = usePermessiCampoOm(oggetto.name)
  const targetTipo = standard ? oggetto.name : 'oggetto'
  const targetOggettoId = standard ? null : oggetto.id
  const { groups: gruppiRelazioni } = useRelazioniInEntrata(
    targetTipo,
    targetOggettoId
  )

  const campi: CampoLayout[] = useMemo(() => {
    if (standard) {
      const sezioni =
        oggetto.name === 'azienda' ? sezioniAzienda : sezioniContatto
      const nelForm = (sezioni ?? []).flatMap((s) =>
        s.campi.map((c) => ({ key: c.key, label: c.label }))
      )
      // I campi calcolati del catalogo (es. Stato marketing) si dispongono come gli altri: la scheda li mostra al loro posto.
      const chiavi = new Set(nelForm.map((c) => c.key))
      const calcolati = (
        oggetto.name === 'azienda' ? catalogoAzienda : catalogoContatto
      )
        .filter((c) => c.calcolata && !chiavi.has(c.key))
        .map((c) => ({ key: c.key, label: c.label, calcolato: true }))
      return [...nelForm, ...calcolati]
    }
    return campiOm
      .filter((c) => ['core', 'custom', 'sistema'].includes(c.origine))
      .map((c) => ({ key: c.name, label: c.etichetta }))
  }, [
    standard,
    oggetto.name,
    sezioniAzienda,
    sezioniContatto,
    campiOm,
    catalogoAzienda,
    catalogoContatto,
  ])

  const etichetta = useMemo(
    () => new Map(campi.map((c) => [c.key, c.label])),
    [campi]
  )

  const { data: salvato, isLoading } = useQuery({
    queryKey: ['om', 'layout', oggetto.name],
    queryFn: async () =>
      (
        await api.get<{
          sezioni: SezioneLayout[]
          relazioni: RelazioneLayout[]
        }>(`/admin/object-manager/oggetti/${oggetto.name}/layout`)
      ).data,
  })

  // Senza layout salvato la scheda usa le sezioni di default: l'editor parte da quelle, così si riordina il layout
  // reale (per esempio Partita IVA prima di Ragione sociale) senza ricostruirlo da zero.
  const predefinito: SezioneLayout[] = useMemo(() => {
    if (standard) {
      const sezioni =
        oggetto.name === 'azienda' ? sezioniAzienda : sezioniContatto
      return (sezioni ?? []).map((s, i) => ({
        id: `d${i}`,
        titolo: s.titolo,
        colonne: 2,
        campi: s.campi.map((c) => c.key),
      }))
    }
    return campi.length
      ? [
          {
            id: 'd0',
            titolo: oggetto.nome,
            colonne: 2,
            campi: campi.map((c) => c.key),
          },
        ]
      : []
  }, [
    standard,
    oggetto.name,
    oggetto.nome,
    sezioniAzienda,
    sezioniContatto,
    campi,
  ])
  const base =
    salvato && salvato.sezioni.length > 0 ? salvato.sezioni : predefinito
  const relazioniBase = useMemo(() => {
    const salvate = new Map(
      (salvato?.relazioni ?? []).map((relazione) => [
        relazione.chiave,
        relazione.presentazione,
      ])
    )
    return gruppiRelazioni.map((gruppo) => ({
      chiave: gruppo.key,
      presentazione: salvate.get(gruppo.key) ?? 'tab',
    })) as RelazioneLayout[]
  }, [gruppiRelazioni, salvato?.relazioni])

  // Null finché non si modifica: la bozza è il layout di partenza (salvato o di default).
  const [modifiche, setBozza] = useState<SezioneLayout[] | null>(null)
  const [modificheRelazioni, setModificheRelazioni] = useState<
    RelazioneLayout[] | null
  >(null)
  const bozza = modifiche ?? base
  const relazioniBozza = modificheRelazioni ?? relazioniBase
  const aggiorna = (fn: (b: SezioneLayout[]) => SezioneLayout[]) =>
    setBozza(fn(bozza))
  const aggiornaRelazione = (chiave: string, presentazione: 'tab' | 'scheda') =>
    setModificheRelazioni((corrente) =>
      (corrente ?? relazioniBozza).map((relazione) =>
        relazione.chiave === chiave
          ? { ...relazione, presentazione }
          : relazione
      )
    )

  const piazzati = new Set(bozza.flatMap((s) => s.campi))
  const nonPosizionati = campi.filter((c) => !piazzati.has(c.key))

  // Il livello per Utente di un campo: nei custom il permesso ha la chiave «custom.<nome>», Name resta «name».
  const nascostoPerUtente = (key: string) => {
    const chiave = standard || key === 'name' ? key : `custom.${key}`
    return (
      permessi.find((p: PermessoCampoOm) => p.chiave === chiave)?.user ===
      'Nascosto'
    )
  }

  const aggiornaSezione = (
    id: string,
    cambia: (s: SezioneLayout) => SezioneLayout
  ) => aggiorna((b) => b.map((s) => (s.id === id ? cambia(s) : s)))

  /** Campo che si sta trascinando. */
  const [trascinato, setTrascinato] = useState<{ key: string } | null>(null)

  /** Inserisce il campo trascinato nella sezione `aId` alla posizione `indice`; con `aId` null torna tra gli «Altri campi». */
  const rilasciaTrascinato = (aId: string | null, indice: number) => {
    if (!trascinato) return
    const { key } = trascinato
    setTrascinato(null)
    aggiorna((b) => {
      const senza = b.map((s) => ({
        ...s,
        campi: s.campi.filter((k) => k !== key),
      }))
      if (aId === null) return senza
      return senza.map((s) =>
        s.id === aId
          ? {
              ...s,
              campi: [
                ...s.campi.slice(0, indice),
                key,
                ...s.campi.slice(indice),
              ],
            }
          : s
      )
    })
  }

  /** Sposta un campo nella sezione indicata, o lo toglie dal layout (sezione «nessuna»). */
  const sposta = (key: string, verso: string) =>
    aggiorna((b) =>
      b.map((s) => ({
        ...s,
        campi:
          s.id === verso
            ? [...s.campi.filter((k) => k !== key), key]
            : s.campi.filter((k) => k !== key),
      }))
    )

  const muoviCampo = (sezioneId: string, key: string, dove: -1 | 1) =>
    aggiornaSezione(sezioneId, (s) => {
      const i = s.campi.indexOf(key)
      const j = i + dove
      if (j < 0 || j >= s.campi.length) return s
      const campiNuovi = [...s.campi]
      ;[campiNuovi[i], campiNuovi[j]] = [campiNuovi[j], campiNuovi[i]]
      return { ...s, campi: campiNuovi }
    })

  const muoviSezione = (indice: number, dove: -1 | 1) =>
    aggiorna((b) => {
      const j = indice + dove
      if (j < 0 || j >= b.length) return b
      const nuova = [...b]
      ;[nuova[indice], nuova[j]] = [nuova[j], nuova[indice]]
      return nuova
    })

  const aggiungiSezione = () =>
    aggiorna((b) => [
      ...b,
      {
        id: `s${Date.now().toString(36)}${b.length}`,
        titolo: t('objectManager.layoutNuovaSezione'),
        colonne: 2,
        campi: [],
      },
    ])

  /** Mette in una sezione nuova tutti i campi non posizionati, nell'ordine in cui compaiono: poi si riordinano con le frecce. */
  const spostaTuttiInNuovaSezione = () =>
    aggiorna((b) => [
      ...b,
      {
        id: `s${Date.now().toString(36)}${b.length}`,
        titolo: t('objectManager.layoutNuovaSezione'),
        colonne: 2,
        campi: nonPosizionati.map((c) => c.key),
      },
    ])

  const salva = useMutation({
    mutationFn: async () =>
      api.put(`/admin/object-manager/oggetti/${oggetto.name}/layout`, {
        sezioni: bozza,
        relazioni: relazioniBozza,
      }),
    onSuccess: () => {
      toast.success(t('objectManager.layoutSalvato'))
      qc.invalidateQueries({ queryKey: ['om', 'layout', oggetto.name] })
      qc.invalidateQueries({ queryKey: ['layout', oggetto.name] })
    },
    onError: (e) => toast.error(errorMessage(e)),
  })

  const modificato =
    JSON.stringify(bozza) !== JSON.stringify(base) ||
    JSON.stringify(relazioniBozza) !== JSON.stringify(relazioniBase)
  const titoloAltri = t('objectManager.layoutAltriCampi')

  return (
    <div className='grid gap-6'>
      <p className='text-sm text-muted-foreground'>
        {t('objectManager.layoutDesc')}
      </p>

      {!isLoading && bozza.length === 0 && (
        <p className='text-sm text-muted-foreground'>
          {t('objectManager.layoutDefault')}
        </p>
      )}

      <div className='grid gap-4'>
        {bozza.map((s, indice) => (
          <div key={s.id} className='grid gap-3 rounded-md border p-4'>
            <div className='flex flex-wrap items-center gap-2'>
              <Input
                aria-label={t('objectManager.layoutTitoloSezione')}
                value={s.titolo}
                maxLength={80}
                onChange={(e) =>
                  aggiornaSezione(s.id, (x) => ({
                    ...x,
                    titolo: e.target.value,
                  }))
                }
                className='max-w-xs'
              />
              <Select
                value={String(s.colonne)}
                onValueChange={(v) =>
                  aggiornaSezione(s.id, (x) => ({
                    ...x,
                    colonne: v === '1' ? 1 : 2,
                  }))
                }
              >
                <SelectTrigger
                  className='w-36'
                  aria-label={t('objectManager.layoutColonne')}
                >
                  <SelectValue />
                </SelectTrigger>
                <SelectContent>
                  <SelectItem value='1'>
                    {t('objectManager.layoutUnaColonna')}
                  </SelectItem>
                  <SelectItem value='2'>
                    {t('objectManager.layoutDueColonne')}
                  </SelectItem>
                </SelectContent>
              </Select>
              <Button
                variant='ghost'
                size='icon'
                aria-label={t('objectManager.layoutSu')}
                disabled={indice === 0}
                onClick={() => muoviSezione(indice, -1)}
              >
                <ArrowUp />
              </Button>
              <Button
                variant='ghost'
                size='icon'
                aria-label={t('objectManager.layoutGiu')}
                disabled={indice === bozza.length - 1}
                onClick={() => muoviSezione(indice, 1)}
              >
                <ArrowDown />
              </Button>
              <Button
                variant='ghost'
                size='icon'
                aria-label={t('objectManager.layoutEliminaSezione')}
                onClick={() => aggiorna((b) => b.filter((x) => x.id !== s.id))}
              >
                <Trash2 />
              </Button>
            </div>

            <ul
              className='grid gap-2'
              onDragOver={(e) => {
                if (!trascinato) return
                e.preventDefault()
              }}
              onDrop={(e) => {
                e.preventDefault()
                rilasciaTrascinato(s.id, s.campi.length)
              }}
            >
              {s.campi.map((key, i) => (
                <li
                  key={key}
                  draggable
                  onDragStart={() => setTrascinato({ key })}
                  onDragEnd={() => setTrascinato(null)}
                  onDragOver={(e) => {
                    if (!trascinato) return
                    e.preventDefault()
                    e.stopPropagation()
                  }}
                  onDrop={(e) => {
                    e.preventDefault()
                    e.stopPropagation()
                    rilasciaTrascinato(s.id, i)
                  }}
                  className={`flex cursor-grab flex-wrap items-center gap-2 text-sm ${trascinato?.key === key ? 'opacity-50' : ''}`}
                >
                  <span className='min-w-48 flex-1'>
                    {etichetta.get(key) ?? key}{' '}
                    <span className='font-mono text-xs text-muted-foreground'>
                      ({key})
                    </span>
                    {nascostoPerUtente(key) && (
                      <Badge variant='outline' className='ms-2'>
                        {t('objectManager.layoutNascostoUtente')}
                      </Badge>
                    )}
                  </span>
                  <Button
                    variant='ghost'
                    size='icon'
                    aria-label={t('objectManager.layoutSu')}
                    disabled={i === 0}
                    onClick={() => muoviCampo(s.id, key, -1)}
                  >
                    <ArrowUp />
                  </Button>
                  <Button
                    variant='ghost'
                    size='icon'
                    aria-label={t('objectManager.layoutGiu')}
                    disabled={i === s.campi.length - 1}
                    onClick={() => muoviCampo(s.id, key, 1)}
                  >
                    <ArrowDown />
                  </Button>
                  <Select
                    value={NESSUNA}
                    onValueChange={(v) =>
                      v !== NESSUNA &&
                      sposta(key, v === NESSUNA_USCITA ? '' : v)
                    }
                  >
                    <SelectTrigger
                      className='w-44'
                      aria-label={t('objectManager.layoutSpostaIn')}
                    >
                      <SelectValue
                        placeholder={t('objectManager.layoutSpostaIn')}
                      />
                    </SelectTrigger>
                    <SelectContent>
                      {bozza
                        .filter((x) => x.id !== s.id)
                        .map((x) => (
                          <SelectItem key={x.id} value={x.id}>
                            {x.titolo}
                          </SelectItem>
                        ))}
                      <SelectItem value={NESSUNA_USCITA}>
                        {titoloAltri}
                      </SelectItem>
                    </SelectContent>
                  </Select>
                </li>
              ))}
              {s.campi.length === 0 && (
                <li className='text-sm text-muted-foreground'>
                  {t('objectManager.layoutSezioneVuota')}
                </li>
              )}
            </ul>
          </div>
        ))}
      </div>

      <Button variant='outline' className='w-fit' onClick={aggiungiSezione}>
        <Plus />
        {t('objectManager.layoutAggiungiSezione')}
      </Button>

      {nonPosizionati.length > 0 && (
        <div className='grid gap-2 rounded-md border border-dashed p-4'>
          <h3 className='font-semibold'>{titoloAltri}</h3>
          <p className='text-sm text-muted-foreground'>
            {t('objectManager.layoutNonPosizionatiDesc')}
          </p>
          <Button
            variant='outline'
            className='w-fit'
            onClick={spostaTuttiInNuovaSezione}
          >
            <Plus />
            {t('objectManager.layoutSpostaTutti')}
          </Button>
          <ul
            className='grid gap-2'
            onDragOver={(e) => {
              if (!trascinato) return
              e.preventDefault()
            }}
            onDrop={(e) => {
              e.preventDefault()
              rilasciaTrascinato(null, 0)
            }}
          >
            {nonPosizionati.map((c) => (
              <li
                key={c.key}
                draggable
                onDragStart={() => setTrascinato({ key: c.key })}
                onDragEnd={() => setTrascinato(null)}
                className={`flex cursor-grab flex-wrap items-center gap-2 text-sm ${trascinato?.key === c.key ? 'opacity-50' : ''}`}
              >
                <span className='min-w-48 flex-1'>
                  {c.label}{' '}
                  <span className='font-mono text-xs text-muted-foreground'>
                    ({c.key})
                  </span>
                  {c.calcolato && (
                    <Badge variant='secondary' className='ms-2'>
                      {t('objectManager.layoutCalcolato')}
                    </Badge>
                  )}
                  {nascostoPerUtente(c.key) && (
                    <Badge variant='outline' className='ms-2'>
                      {t('objectManager.layoutNascostoUtente')}
                    </Badge>
                  )}
                </span>
                <Select
                  value={NESSUNA}
                  onValueChange={(v) => v !== NESSUNA && sposta(c.key, v)}
                >
                  <SelectTrigger
                    className='w-44'
                    aria-label={t('objectManager.layoutAggiungiA')}
                  >
                    <SelectValue
                      placeholder={t('objectManager.layoutAggiungiA')}
                    />
                  </SelectTrigger>
                  <SelectContent>
                    {bozza.map((x) => (
                      <SelectItem key={x.id} value={x.id}>
                        {x.titolo}
                      </SelectItem>
                    ))}
                  </SelectContent>
                </Select>
              </li>
            ))}
          </ul>
        </div>
      )}

      <div className='grid gap-3 rounded-md border p-4'>
        <div>
          <h3 className='font-semibold'>
            {t('objectManager.layoutRelazioni')}
          </h3>
          <p className='text-sm text-muted-foreground'>
            {t('objectManager.layoutRelazioniDesc')}
          </p>
        </div>
        {gruppiRelazioni.length === 0 ? (
          <p className='text-sm text-muted-foreground'>
            {t('objectManager.layoutNessunaRelazione')}
          </p>
        ) : (
          <div className='grid gap-2'>
            {gruppiRelazioni.map((gruppo) => {
              const presentazione =
                relazioniBozza.find((x) => x.chiave === gruppo.key)
                  ?.presentazione ?? 'tab'
              return (
                <div
                  key={gruppo.key}
                  className='flex flex-wrap items-center gap-3 rounded border px-3 py-2'
                >
                  <span className='min-w-48 flex-1 text-sm'>
                    {gruppo.label}
                  </span>
                  <Select
                    value={presentazione}
                    onValueChange={(value) =>
                      aggiornaRelazione(
                        gruppo.key,
                        value === 'scheda' ? 'scheda' : 'tab'
                      )
                    }
                  >
                    <SelectTrigger
                      className='w-56'
                      aria-label={t(
                        'objectManager.layoutPresentazioneRelazione'
                      )}
                    >
                      <SelectValue />
                    </SelectTrigger>
                    <SelectContent>
                      <SelectItem value='tab'>
                        {t('objectManager.layoutRelazioneTab')}
                      </SelectItem>
                      <SelectItem value='scheda'>
                        {t('objectManager.layoutRelazioneScheda')}
                      </SelectItem>
                    </SelectContent>
                  </Select>
                </div>
              )
            })}
          </div>
        )}
      </div>

      <div className='grid gap-3'>
        <h3 className='font-semibold'>{t('objectManager.layoutAnteprima')}</h3>
        <div className='grid gap-4 rounded-md bg-muted/40 p-4'>
          {bozza
            .filter((s) => s.campi.length > 0)
            .map((s) => (
              <section key={s.id} className='grid gap-2'>
                <h4 className='text-xs font-semibold text-muted-foreground uppercase'>
                  {s.titolo}
                </h4>
                <div
                  className={
                    s.colonne === 1 ? 'grid gap-2' : 'grid gap-2 sm:grid-cols-2'
                  }
                >
                  {s.campi.map((key) => (
                    <div
                      key={key}
                      className='rounded border bg-background px-3 py-2 text-sm'
                    >
                      {etichetta.get(key) ?? key}
                    </div>
                  ))}
                </div>
              </section>
            ))}
        </div>
      </div>

      <div className='flex justify-end gap-2'>
        <Button
          variant='outline'
          disabled={!modificato || salva.isPending}
          onClick={() => setBozza(null)}
        >
          {t('objectManager.annulla')}
        </Button>
        <Button
          disabled={!modificato || salva.isPending}
          onClick={() => salva.mutate()}
        >
          {t('objectManager.salvaLayout')}
        </Button>
      </div>
    </div>
  )
}
