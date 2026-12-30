import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { api } from '@/lib/api'

export type Diritto = 'Lettura' | 'Modifica'

export type UtenteSelezionabile = { id: string; nome: string; email: string }

export type CondivisioneDto = {
  utenteId: string | null
  tutti: boolean
  nome: string
  diritto: Diritto
}

export type CondivisioniDto = {
  proprietarioId: string | null
  proprietarioNome: string
  condivisioni: CondivisioneDto[]
  puoGestire: boolean
}

export type CondivisioneInput = { utenteId: string | null; tutti: boolean; diritto: Diritto }

export type CondividiSempreDto = { attiva: boolean; condivisioni: CondivisioneDto[] }

/** Righe dell'editor: un destinatario oppure «tutti gli utenti», con l'etichetta già tradotta. */
export type RigaCondivisione = CondivisioneInput & { etichetta: string }

/** Dal server alle righe dell'editor: l'etichetta di «tutti» è tradotta, quella degli utenti viene dal server. */
export function righeDa(condivisioni: CondivisioneDto[], etichettaTutti: string): RigaCondivisione[] {
  return condivisioni.map((c) => ({
    utenteId: c.utenteId,
    tutti: c.tutti,
    diritto: c.diritto,
    etichetta: c.tutti ? etichettaTutti : c.nome,
  }))
}

/** Utenti attivi che si possono scegliere come destinatari (chiunque sia autenticato). */
export function useUtentiSelezionabili() {
  return useQuery({
    queryKey: ['condivisione-utenti'],
    queryFn: async () => (await api.get<UtenteSelezionabile[]>('/condivisione/utenti')).data,
    staleTime: 60_000,
  })
}

/** Condivisioni di un record. `base` è il percorso del record, es. `/aziende/12`. */
export function useCondivisioni(base: string, abilitata: boolean) {
  return useQuery({
    queryKey: ['condivisioni', base],
    queryFn: async () => (await api.get<CondivisioniDto>(`${base}/condivisioni`)).data,
    enabled: abilitata,
  })
}

export function useSalvaCondivisioni(base: string) {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: async (condivisioni: CondivisioneInput[]) =>
      (await api.put<CondivisioniDto>(`${base}/condivisioni`, { condivisioni })).data,
    onSuccess: (dati) => qc.setQueryData(['condivisioni', base], dati),
  })
}

/** Solo Admin: riassegna un record a un altro utente. */
export function useAssegnaProprietario() {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: async (vars: { entita: 'azienda' | 'oggetto'; id: number; proprietarioId: string }) =>
      api.post('/admin/proprietari/assegna', { entita: vars.entita, ids: [vars.id], proprietarioId: vars.proprietarioId }),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['condivisioni'] }),
  })
}

export function useCondividiSempre() {
  return useQuery({
    queryKey: ['condividi-sempre'],
    queryFn: async () => (await api.get<CondividiSempreDto>('/auth/me/condivisione-predefinita')).data,
  })
}

export function useSalvaCondividiSempre() {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: async (vars: { attiva: boolean; condivisioni: CondivisioneInput[] }) =>
      api.put('/auth/me/condivisione-predefinita', vars),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['condividi-sempre'] }),
  })
}
