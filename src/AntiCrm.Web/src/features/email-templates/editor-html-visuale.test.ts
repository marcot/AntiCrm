import { describe, expect, it, vi } from 'vitest'
import { gestisciInvioConBr } from './editor-html-a-capo'

describe('gestisciInvioConBr', () => {
  it('blocca Enter e inserisce un singolo br nel punto del cursore', () => {
    const editor = document.createElement('div')
    editor.contentEditable = 'true'
    editor.textContent = 'prima'
    document.body.append(editor)

    const selection = window.getSelection()!
    const range = document.createRange()
    range.setStart(editor.firstChild!, editor.textContent!.length)
    range.collapse(true)
    selection.removeAllRanges()
    selection.addRange(range)

    const preventDefault = vi.fn()
    const handled = gestisciInvioConBr({
      currentTarget: editor,
      key: 'Enter',
      preventDefault,
    } as unknown as React.KeyboardEvent<HTMLDivElement>)

    expect(handled).toBe(true)
    expect(preventDefault).toHaveBeenCalledOnce()
    expect(editor.innerHTML).toBe('prima<br>')
    editor.remove()
  })

  it('ignora i tasti diversi da Enter', () => {
    const preventDefault = vi.fn()
    const editor = document.createElement('div')

    expect(
      gestisciInvioConBr({
        currentTarget: editor,
        key: 'a',
        preventDefault,
      } as unknown as React.KeyboardEvent<HTMLDivElement>)
    ).toBe(false)
    expect(preventDefault).not.toHaveBeenCalled()
  })

  it('blocca Enter anche quando il browser non espone una selezione', () => {
    const preventDefault = vi.fn()
    const editor = document.createElement('div')
    const getSelection = vi.spyOn(window, 'getSelection').mockReturnValue(null)

    expect(
      gestisciInvioConBr({
        currentTarget: editor,
        key: 'Enter',
        preventDefault,
      } as unknown as React.KeyboardEvent<HTMLDivElement>)
    ).toBe(true)
    expect(preventDefault).toHaveBeenCalledOnce()
    getSelection.mockRestore()
  })

  it('non modifica il contenuto quando la selezione è fuori dall’editor', () => {
    const editor = document.createElement('div')
    const outside = document.createElement('div')
    outside.textContent = 'fuori'
    document.body.append(editor, outside)

    const selection = window.getSelection()!
    const range = document.createRange()
    range.selectNodeContents(outside)
    range.collapse(false)
    selection.removeAllRanges()
    selection.addRange(range)

    const preventDefault = vi.fn()
    expect(
      gestisciInvioConBr({
        currentTarget: editor,
        key: 'Enter',
        preventDefault,
      } as unknown as React.KeyboardEvent<HTMLDivElement>)
    ).toBe(true)
    expect(preventDefault).toHaveBeenCalledOnce()
    expect(editor.innerHTML).toBe('')
    editor.remove()
    outside.remove()
  })
})
