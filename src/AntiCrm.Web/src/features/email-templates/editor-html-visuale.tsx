import { useCallback, useEffect, useRef, useState } from 'react'
import { Bold, Italic, Link2, List, Underline } from 'lucide-react'
import { Button } from '@/components/ui/button'
import { Tabs, TabsList, TabsTrigger } from '@/components/ui/tabs'
import { Textarea } from '@/components/ui/textarea'
import { gestisciInvioConBr } from './editor-html-a-capo'
import { sanitizzaHtml, urlLinkConsentito } from './sanitizza'

/**
 * Editor HTML con modalità Visuale (contenteditable con barra strumenti) e HTML.
 * Il valore cambia solo dopo una modifica reale: il browser riscrive il markup (es. aggiunge <tbody>),
 * quindi senza interventi dell'utente l'HTML resta identico all'originale.
 */
export function EditorHtmlVisuale({
  id,
  value,
  onChange,
  placeholder,
  minHeightClass = 'min-h-40',
}: {
  id?: string
  value: string
  onChange: (html: string) => void
  placeholder?: string
  minHeightClass?: string
}) {
  const [mode, setMode] = useState<'visual' | 'html'>('visual')
  const el = useRef<HTMLDivElement | null>(null)
  const corrente = useRef(value)
  useEffect(() => {
    corrente.current = value
  }, [value])

  // Il contenuto si scrive quando l'elemento viene davvero collegato (apertura e ritorno alla modalità Visuale).
  const monta = useCallback((node: HTMLDivElement | null) => {
    el.current = node
    if (node) node.innerHTML = sanitizzaHtml(corrente.current)
  }, [])

  const dalVisuale = () => {
    if (el.current) onChange(el.current.innerHTML)
  }

  const comando = (command: string, arg?: string) => {
    el.current?.focus()
    document.execCommand(command, false, arg)
    dalVisuale()
  }

  return (
    <div className='grid gap-2'>
      <Tabs value={mode} onValueChange={(v) => setMode(v as typeof mode)}>
        <TabsList aria-label='Modalità editor'>
          <TabsTrigger value='visual'>Visuale</TabsTrigger>
          <TabsTrigger value='html'>HTML</TabsTrigger>
        </TabsList>
      </Tabs>
      {mode === 'visual' ? (
        <div className='overflow-hidden rounded-md border bg-white text-black'>
          <div className='flex flex-wrap items-center gap-1 border-b bg-muted/30 p-2'>
            <Strumento label='Grassetto' onClick={() => comando('bold')}>
              <Bold />
            </Strumento>
            <Strumento label='Corsivo' onClick={() => comando('italic')}>
              <Italic />
            </Strumento>
            <Strumento
              label='Sottolineato'
              onClick={() => comando('underline')}
            >
              <Underline />
            </Strumento>
            <span className='mx-1 h-5 w-px bg-border' aria-hidden='true' />
            <Strumento
              label='Elenco puntato'
              onClick={() => comando('insertUnorderedList')}
            >
              <List />
            </Strumento>
            <Strumento
              label='Inserisci link'
              onClick={() => {
                const url = window.prompt('URL del link')
                if (url && urlLinkConsentito(url))
                  comando('createLink', url.trim())
              }}
            >
              <Link2 />
            </Strumento>
          </div>
          <div
            id={id}
            ref={monta}
            contentEditable
            role='textbox'
            aria-label='Editor visuale'
            aria-multiline='true'
            data-placeholder={placeholder}
            className={`${minHeightClass} overflow-auto p-4 text-sm leading-6 outline-none focus-visible:ring-2 focus-visible:ring-ring`}
            onKeyDown={(event) => {
              if (gestisciInvioConBr(event)) dalVisuale()
            }}
            onInput={dalVisuale}
            suppressContentEditableWarning
          />
        </div>
      ) : (
        <Textarea
          id={id}
          className={`${minHeightClass} font-mono text-xs`}
          placeholder={placeholder}
          value={value}
          onChange={(e) => onChange(e.target.value)}
        />
      )}
    </div>
  )
}

/**
 * Stessa resa della modalità Visuale dell'editor, ma in sola lettura: niente barra strumenti
 * e nessuna modifica possibile. I link si aprono in una nuova scheda.
 */
export function AnteprimaHtml({
  html,
  minHeightClass = 'min-h-24',
}: {
  html: string
  minHeightClass?: string
}) {
  const monta = useCallback(
    (node: HTMLDivElement | null) => {
      if (!node) return
      node.innerHTML = sanitizzaHtml(html)
      node.querySelectorAll('a').forEach((a) => {
        a.target = '_blank'
        a.rel = 'noreferrer noopener'
      })
    },
    [html]
  )
  return (
    <div
      ref={monta}
      role='document'
      aria-label='Anteprima email'
      className={`${minHeightClass} overflow-auto rounded-md border bg-white p-4 text-sm leading-6 whitespace-normal text-black`}
    />
  )
}

function Strumento({
  label,
  onClick,
  children,
}: {
  label: string
  onClick: () => void
  children: React.ReactNode
}) {
  return (
    <Button
      type='button'
      variant='ghost'
      size='icon'
      className='size-8'
      aria-label={label}
      title={label}
      onMouseDown={(event) => event.preventDefault()}
      onClick={onClick}
    >
      {children}
    </Button>
  )
}
