/**
 * List of available font names (visit the url `/settings/appearance`).
 * This array is used to generate dynamic font classes (e.g., `font-inter`, `font-manrope`).
 *
 * 📝 How to Add a New Font (Tailwind v4+):
 * 1. Add the font name here.
 * 2. Update the `<link>` tag in 'index.html' to include the new font from Google Fonts (or any other source).
 * 3. Add the new font family to 'styles/theme.css' using the `@theme inline` and `font-family` CSS variable.
 * 4. Add `font-<name>` to the `@source inline(...)` safelist in 'styles/index.css': the class is built at runtime
 *    (`font-${font}`), so Tailwind cannot find it by scanning the source.
 *
 * Example:
 * fonts.ts           → Add 'roboto' to this array.
 * index.html         → Add Google Fonts link for Roboto.
 * theme.css          → Add the new font in the CSS, e.g.:
 *   @theme inline {
 *      // ... other font families
 *      --font-roboto: 'Roboto', var(--font-sans);
 *   }
 */
export const fonts = [
  'ibm-plex-sans',
  'inter',
  'manrope',
  'dm-sans',
  'plus-jakarta-sans',
  'work-sans',
  'ibm-plex-sans',
  'source-sans-3',
  'nunito-sans',
  'figtree',
  'system',
] as const

/** Nome mostrato nel selettore dell'Aspetto. */
export const fontLabels: Record<(typeof fonts)[number], string> = {
  'ibm-plex-sans': 'IBM Plex Sans',
  inter: 'Inter',
  manrope: 'Manrope',
  'dm-sans': 'DM Sans',
  'plus-jakarta-sans': 'Plus Jakarta Sans',
  'work-sans': 'Work Sans',
  'source-sans-3': 'Source Sans 3',
  'nunito-sans': 'Nunito Sans',
  figtree: 'Figtree',
  system: 'Sistema',
}
