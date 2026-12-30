import { useQuery } from '@tanstack/react-query'
import { api, type CampoCustom, type TipoChiave, type Entita } from '@/lib/api'
import { useCatalogo, useQualifiche } from './catalogo'
import type { CampoDef, Sezione } from './campi-form'
import { tipiAzienda } from '@/features/email-templates/model'

export function useCampiCustom() {
  return useQuery({ queryKey: ['campi-custom'], queryFn: async () => (await api.get<CampoCustom[]>('/campi-custom')).data, staleTime: 60_000 })
}

export function useTipiChiave() {
  return useQuery({ queryKey: ['tipi-chiave'], queryFn: async () => (await api.get<TipoChiave[]>('/tipi-chiave')).data, staleTime: 60_000 })
}

export type DefaultCampo = { name: string; tipo: CampoDef['tipo']; opzioni: string[] | null; default: string | null }

export function useDefaultCampi(entita: Entita) {
  return useQuery({
    queryKey: ['default-campi', entita],
    queryFn: async () => (await api.get<DefaultCampo[]>('/default-campi', { params: { entita } })).data,
    staleTime: 60_000,
  })
}

export function useValoriPredefiniti(entita: Entita) {
  const { data: core } = useDefaultCampi(entita)
  const { data: customFields } = useCampiCustom()
  if (!core || !customFields) return null
  return Object.fromEntries([
    ...core.filter((x) => x.default !== null).map((x) => [x.name, x.default!]),
    ...customFields.filter((x) => x.entita === entita && x.attivo && x.default !== null).map((x) => [`custom.${x.name}`, x.default!]),
  ]) as Record<string, string>
}

/** Applica alle sezioni il colore di evidenza che il catalogo ha per ciascuna colonna (campi core, custom e di sistema). */
function conEvidenza(sezioni: Sezione[], colonne: { key: string; evidenza?: string | null }[] | undefined): Sezione[] {
  if (!colonne) return sezioni
  const colori = new Map(colonne.filter((c) => c.evidenza).map((c) => [c.key, c.evidenza]))
  return sezioni.map((s) => ({ ...s, campi: s.campi.map((c) => (colori.has(c.key) ? { ...c, evidenza: colori.get(c.key) } : c)) }))
}

function custom(campi: CampoCustom[], entita: 'Azienda' | 'Contatto'): CampoDef[] {
  return campi
    .filter((c) => c.entita === entita && c.attivo)
    .map((c) => ({ key: `custom.${c.name}`, label: c.etichetta, tipo: c.tipo, opzioni: c.opzioni ?? undefined, obbligatorio: false }))
}

export function useSezioniAzienda(): Sezione[] | null {
  const { data: colonneAzienda } = useCatalogo('Azienda')
  const { data: qualifiche } = useQualifiche()
  const { data: campi } = useCampiCustom()
  const { data: tipi } = useTipiChiave()
  if (!qualifiche || !campi || !tipi) return null
  const sezioni: Sezione[] = [
    {
      titolo: 'Anagrafica',
      campi: [
        { key: 'ragioneSociale', label: 'Ragione sociale', tipo: 'Testo', obbligatorio: true, ampio: true },
        { key: 'partitaIva', label: 'Partita IVA', tipo: 'Testo', descrizione: 'Facoltativa. Il prefisso IT e gli spazi vengono tolti.' },
        { key: 'qualifica', label: 'Qualifica', tipo: 'Lista', obbligatorio: true, opzioni: qualifiche.filter((q) => q.attiva).map((q) => q.nome) },
        { key: 'tipoAzienda', label: 'Tipo Azienda', tipo: 'Lista', opzioni: [...tipiAzienda] },
        { key: 'sito', label: 'Sito', tipo: 'Url' },
        { key: 'telefono', label: 'Telefono (centralino)', tipo: 'Testo' },
        { key: 'citta', label: 'Città', tipo: 'Testo' },
        { key: 'provincia', label: 'Provincia', tipo: 'Testo', descrizione: 'Sigla (es. TO) o nome per esteso.' },
        { key: 'regione', label: 'Regione', tipo: 'Testo' },
        { key: 'nazione', label: 'Nazione', tipo: 'Testo' },
        { key: 'fatturato', label: 'Fatturato (€)', tipo: 'Numero' },
        { key: 'linkedInAzienda', label: 'Pagina LinkedIn aziendale', tipo: 'Url' },
      ],
    },
    {
      titolo: 'Verifica',
      campi: [
        { key: 'confidenza', label: 'Livello di confidenza', tipo: 'Lista', opzioni: ['Alta', 'Media', 'Bassa'] },
        { key: 'fontePrincipale', label: 'Fonte principale', tipo: 'Url' },
        { key: 'note', label: 'Note', tipo: 'TestoLungo' },
      ],
    },
  ]
  const cc = custom(campi, 'Azienda')
  if (cc.length) sezioni.push({ titolo: 'Campi custom', campi: cc })
  if (tipi.length)
    sezioni.push({
      titolo: 'Chiavi esterne',
      // Le chiavi normalizzate come URL o dominio si mostrano come link (es. «Pagina LinkedIn aziendale»).
      campi: tipi.map((t) => ({ key: `chiave.${t.codice}`, label: t.nome, tipo: t.normalizzazione === 'Testo' ? 'Testo' : 'Url', descrizione: `Normalizzata come ${t.normalizzazione.toLowerCase()}.` })),
    })
  return conEvidenza(sezioni, colonneAzienda)
}

export function useSezioniContatto(): Sezione[] | null {
  const { data: colonneContatto } = useCatalogo('Contatto')
  const { data: campi } = useCampiCustom()
  if (!campi) return null
  const sezioni: Sezione[] = [
    {
      titolo: 'Contatto',
      campi: [
        { key: 'nome', label: 'Nome', tipo: 'Testo', obbligatorio: true },
        { key: 'cognome', label: 'Cognome', tipo: 'Testo' },
        { key: 'ruolo', label: 'Ruolo', tipo: 'Testo', ampio: true },
        { key: 'email', label: 'Email', tipo: 'Email' },
        { key: 'tipoEmail', label: 'Tipo email', tipo: 'Lista', opzioni: ['nominativa verificata', 'generica aziendale', 'pubblicata ma non personale', 'Non trovato'] },
        { key: 'telefono', label: 'Telefono', tipo: 'Testo' },
        { key: 'linkedIn', label: 'Profilo LinkedIn', tipo: 'Url' },
        { key: 'attivo', label: 'Lavora ancora in questa azienda', tipo: 'Booleano' },
        { key: 'note', label: 'Note', tipo: 'TestoLungo' },
      ],
    },
  ]
  const cc = custom(campi, 'Contatto')
  if (cc.length) sezioni.push({ titolo: 'Campi custom', campi: cc })
  return conEvidenza(sezioni, colonneContatto)
}
