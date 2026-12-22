import Markdown, { type Components } from 'react-markdown'
import remarkGfm from 'remark-gfm'

/**
 * Elementi del markdown con lo stile della chat. Il progetto non ha il plugin typography: ogni elemento ha le sue classi,
 * pensate per il fumetto stretto dell'assistente.
 */
const componenti: Components = {
  p: ({ node: _node, ...props }) => (
    <p className='my-2 first:mt-0 last:mb-0' {...props} />
  ),
  ul: ({ node: _node, ...props }) => (
    <ul className='my-2 list-disc space-y-1 ps-5' {...props} />
  ),
  ol: ({ node: _node, ...props }) => (
    <ol className='my-2 list-decimal space-y-1 ps-5' {...props} />
  ),
  h1: ({ node: _node, ...props }) => (
    <h3 className='mt-3 mb-1 text-lg font-semibold first:mt-0' {...props} />
  ),
  h2: ({ node: _node, ...props }) => (
    <h3 className='mt-3 mb-1 text-base font-semibold first:mt-0' {...props} />
  ),
  h3: ({ node: _node, ...props }) => (
    <h4 className='mt-3 mb-1 text-base font-semibold first:mt-0' {...props} />
  ),
  a: ({ node: _node, ...props }) => (
    <a
      className='text-primary underline underline-offset-2'
      target='_blank'
      rel='noopener noreferrer'
      {...props}
    />
  ),
  code: ({ node: _node, ...props }) => (
    <code
      className='rounded bg-background/70 px-1 py-0.5 font-mono text-[0.85em]'
      {...props}
    />
  ),
  pre: ({ node: _node, ...props }) => (
    <pre
      className='my-2 overflow-x-auto rounded-md bg-background/70 p-2 text-sm [&_code]:bg-transparent [&_code]:p-0'
      {...props}
    />
  ),
  blockquote: ({ node: _node, ...props }) => (
    <blockquote
      className='my-2 border-s-2 border-border ps-3 text-muted-foreground'
      {...props}
    />
  ),
  hr: () => <hr className='my-3 border-border' />,
  // Niente immagini: si caricherebbero da sole verso URL scelti dal modello, che legge anche dati del CRM scritti da
  // terzi (prompt injection → esfiltrazione nei parametri dell'URL). Resta solo il testo alternativo.
  img: ({ alt }) => (alt ? <span className='italic'>{alt}</span> : null),
  table: ({ node: _node, ...props }) => (
    <div className='my-2 overflow-x-auto'>
      <table className='w-full border-collapse text-sm' {...props} />
    </div>
  ),
  th: ({ node: _node, ...props }) => (
    <th
      className='border border-border px-2 py-1 text-start font-semibold'
      {...props}
    />
  ),
  td: ({ node: _node, ...props }) => (
    <td className='border border-border px-2 py-1 align-top' {...props} />
  ),
}

/**
 * Risposta dell'assistente in markdown. react-markdown non interpreta l'HTML grezzo e neutralizza gli URL pericolosi
 * (es. javascript:), quindi il testo del modello non può iniettare markup. Le immagini non vengono caricate.
 */
export function MarkdownAssistente({ testo }: { testo: string }) {
  return (
    <div className='break-words'>
      <Markdown remarkPlugins={[remarkGfm]} components={componenti}>
        {testo}
      </Markdown>
    </div>
  )
}
