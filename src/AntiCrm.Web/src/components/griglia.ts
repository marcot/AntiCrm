/**
 * Griglie di dati che non scrollano mai in orizzontale, in tre forme scelte dallo spazio del contenitore (non della
 * finestra, perché la barra laterale ne consuma una parte). Il contenitore deve avere `GRIGLIA.contenitore`:
 * - da `5xl` (64rem): tabella a colonne fisse; le larghezze stanno sulle intestazioni e le colonne di prosa si dividono il resto;
 * - da `2xl` (42rem) a `5xl`: ogni riga è una griglia a due colonne (le celle seguono l'ordine del DOM, riga per riga);
 * - sotto `2xl`: ogni riga è un blocco impilato.
 * Le intestazioni restano per gli screen reader. Le celle vanno a capo normalmente e spezzano un indirizzo solo se non
 * entra: niente `whitespace-nowrap` e niente sbordi sulla cella accanto.
 *
 * `GRIGLIA_COLONNE` stessa soglia, per le tabelle con molte colonne: la forma a due colonne è paritaria (non ci sono
 * colonne di prosa strette) e le celle lunghe usano `intera` per occupare la riga.
 * Le classi sono scritte per intero (Tailwind non può comporle).
 */
export const GRIGLIA = {
  contenitore: '@container rounded-md border',
  tabella: 'table-fixed @max-5xl:block',
  intestazione: '@max-5xl:sr-only',
  corpo: '@max-5xl:block',
  riga: '@max-2xl:block @2xl:@max-5xl:grid @2xl:@max-5xl:grid-cols-[minmax(0,1fr)_14rem] @max-5xl:py-2',
  cella: 'align-top whitespace-normal [overflow-wrap:anywhere] @max-5xl:block @max-5xl:py-1',
}

export const GRIGLIA_COLONNE = {
  contenitore: '@container rounded-md border',
  tabella: 'table-fixed @max-5xl:block',
  intestazione: '@max-5xl:sr-only',
  corpo: '@max-5xl:block',
  riga: '@max-2xl:block @2xl:@max-5xl:grid @2xl:@max-5xl:grid-cols-2 @max-5xl:py-2',
  cella: 'align-top whitespace-normal [overflow-wrap:anywhere] @max-5xl:block @max-5xl:py-1',
  /** Cella che nella forma a due colonne occupa l'intera riga. */
  intera: '@2xl:@max-5xl:col-span-2',
  /** Etichetta del dato, visibile solo quando l'intestazione di colonna non c'è. */
  etichetta: '@5xl:hidden mb-0.5 block text-xs font-medium text-muted-foreground',
}
