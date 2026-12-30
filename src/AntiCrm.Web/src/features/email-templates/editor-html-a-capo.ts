/**
 * Gestisce l'a capo nell'editor inserendo sempre un elemento `br`, senza
 * lasciare al browser la scelta di creare paragrafi o blocchi div.
 */
export function gestisciInvioConBr(
  event: React.KeyboardEvent<HTMLDivElement>
): boolean {
  if (event.key !== 'Enter') return false

  event.preventDefault()
  const editor = event.currentTarget
  const selection = window.getSelection()
  if (!selection || selection.rangeCount === 0) return true

  const range = selection.getRangeAt(0)
  if (!editor.contains(range.commonAncestorContainer)) return true

  range.deleteContents()
  const br = document.createElement('br')
  range.insertNode(br)
  range.setStartAfter(br)
  range.collapse(true)
  selection.removeAllRanges()
  selection.addRange(range)
  return true
}
