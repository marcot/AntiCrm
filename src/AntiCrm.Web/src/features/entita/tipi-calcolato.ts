import type { TipoColonna } from '@/lib/api'

/** Etichette dei tipi di risultato di un campo calcolato (e dei tipi di colonna in genere). */
export const tipiCalcolato: Record<TipoColonna, string> = {
  Testo: 'Testo',
  Email: 'Email',
  TestoLungo: 'Testo lungo',
  Numero: 'Numero',
  Data: 'Data',
  Booleano: 'Sì/No',
  Url: 'URL',
  Lista: 'Lista di valori',
  Utente: 'Utente',
  Telefono: 'Telefono',
  Valuta: 'Valuta',
  Percentuale: 'Percentuale',
  DataOra: 'Data e ora',
  Ora: 'Ora',
  ListaMultipla: 'Lista multipla',
  Geolocalizzazione: 'Geolocalizzazione',
  RichText: 'Testo ricco',
}
