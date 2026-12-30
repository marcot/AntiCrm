/**
 * Testata delle schede di Aziende, Contatti e Oggetti: titolo a sinistra, bottoniera in alto a destra.
 * La bottoniera non va a capo sotto il titolo (da `md` in su): è il titolo, con il testo che si adatta, a cedere spazio.
 * Sotto `md` la testata si impila e la bottoniera può andare su più righe.
 */
export const testataScheda =
  'flex items-start justify-between gap-x-4 gap-y-3 max-md:flex-col'
export const titoloScheda = 'min-w-0'
export const barraScheda =
  'flex shrink-0 flex-nowrap items-center justify-end gap-1.5 max-md:flex-wrap max-md:justify-start'
