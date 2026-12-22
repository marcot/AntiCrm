import { useRef, useState } from 'react'
import {
  Bold,
  Heading1,
  Heading2,
  Heading3,
  Italic,
  Link2,
  List,
  ListOrdered,
  Minus,
  Quote,
} from 'lucide-react'
import { Button } from '@/components/ui/button'
import { Checkbox } from '@/components/ui/checkbox'
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from '@/components/ui/dialog'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { Textarea } from '@/components/ui/textarea'
import { type Componente, componenteTesto, TESTO_MASSIMO } from './api'
import { ComponenteCard } from './grafico'

type Props = {
  aperto: boolean
  /** null = nuovo componente di testo. */
  iniziale: Componente | null
  onChiudi: () => void
  onSalva: (c: Componente) => void
}

/** Il contenuto si monta solo quando il dialog è aperto: ogni apertura riparte dallo stato iniziale, senza effect. */
export function EditorTesto({ aperto, iniziale, onChiudi, onSalva }: Props) {
  return (
    <Dialog open={aperto} onOpenChange={(o) => !o && onChiudi()}>
      <DialogContent className='max-h-[92vh] overflow-y-auto sm:max-w-3xl'>
        <CorpoEditorTesto
          iniziale={iniziale}
          onChiudi={onChiudi}
          onSalva={onSalva}
        />
      </DialogContent>
    </Dialog>
  )
}

type Strumento = {
  id: string
  etichetta: string
  scorciatoia?: string
  icona: React.ReactNode
  applica: (campo: HTMLTextAreaElement, valore: string) => Modifica
}
type Modifica = { valore: string; da: number; a: number }

/** Racchiude la selezione (o, senza selezione, un segnaposto) fra due marcatori. */
function racchiudi(marcatore: string, segnaposto: string) {
  return (campo: HTMLTextAreaElement, valore: string): Modifica => {
    const { selectionStart: s, selectionEnd: e } = campo
    const scelto = s === e ? segnaposto : valore.slice(s, e)
    const nuovo =
      valore.slice(0, s) + marcatore + scelto + marcatore + valore.slice(e)
    return {
      valore: nuovo,
      da: s + marcatore.length,
      a: s + marcatore.length + scelto.length,
    }
  }
}

/** Mette il prefisso a ogni riga toccata dalla selezione; se tutte lo hanno già, lo toglie. */
function prefissa(prefisso: (i: number) => string, riconosci: RegExp) {
  return (campo: HTMLTextAreaElement, valore: string): Modifica => {
    const s = valore.lastIndexOf('\n', campo.selectionStart - 1) + 1
    const fine = valore.indexOf('\n', campo.selectionEnd)
    const e = fine === -1 ? valore.length : fine
    const righe = valore.slice(s, e).split('\n')
    const tutte = righe.every((r) => riconosci.test(r))
    const nuove = righe.map((r, i) =>
      tutte ? r.replace(riconosci, '') : prefisso(i) + r.replace(riconosci, '')
    )
    const blocco = nuove.join('\n')
    return {
      valore: valore.slice(0, s) + blocco + valore.slice(e),
      da: s,
      a: s + blocco.length,
    }
  }
}

const titolo = (n: number) => prefissa(() => `${'#'.repeat(n)} `, /^#{1,3}\s+/)

const STRUMENTI: Strumento[] = [
  {
    id: 'h1',
    etichetta: 'Titolo grande',
    icona: <Heading1 />,
    applica: titolo(1),
  },
  {
    id: 'h2',
    etichetta: 'Titolo medio',
    icona: <Heading2 />,
    applica: titolo(2),
  },
  {
    id: 'h3',
    etichetta: 'Titolo piccolo',
    icona: <Heading3 />,
    applica: titolo(3),
  },
  {
    id: 'b',
    etichetta: 'Grassetto',
    scorciatoia: 'B',
    icona: <Bold />,
    applica: racchiudi('**', 'testo in grassetto'),
  },
  {
    id: 'i',
    etichetta: 'Corsivo',
    scorciatoia: 'I',
    icona: <Italic />,
    applica: racchiudi('*', 'testo in corsivo'),
  },
  {
    id: 'ul',
    etichetta: 'Elenco puntato',
    icona: <List />,
    applica: prefissa(() => '- ', /^\s*[-*+]\s+/),
  },
  {
    id: 'ol',
    etichetta: 'Elenco numerato',
    icona: <ListOrdered />,
    applica: prefissa((i) => `${i + 1}. `, /^\s*\d+[.)]\s+/),
  },
  {
    id: 'q',
    etichetta: 'Citazione',
    icona: <Quote />,
    applica: prefissa(() => '> ', /^>\s?/),
  },
  {
    id: 'link',
    etichetta: 'Link',
    scorciatoia: 'K',
    icona: <Link2 />,
    applica: (campo, valore) => {
      const { selectionStart: s, selectionEnd: e } = campo
      const scelto = valore.slice(s, e) || 'testo del link'
      const url = 'https://esempio.it'
      const nuovo = `${valore.slice(0, s)}[${scelto}](${url})${valore.slice(e)}`
      const da = s + scelto.length + 3
      return { valore: nuovo, da, a: da + url.length }
    },
  },
  {
    id: 'hr',
    etichetta: 'Linea di separazione',
    icona: <Minus />,
    applica: (campo, valore) => {
      const s = campo.selectionEnd
      const prima = valore.slice(0, s)
      const gap =
        prima.length === 0 || prima.endsWith('\n\n')
          ? ''
          : prima.endsWith('\n')
            ? '\n'
            : '\n\n'
      const nuovo = `${prima}${gap}---\n\n${valore.slice(s)}`
      const pos = prima.length + gap.length + 5
      return { valore: nuovo, da: pos, a: pos }
    },
  },
]

function CorpoEditorTesto({
  iniziale,
  onChiudi,
  onSalva,
}: Omit<Props, 'aperto'>) {
  const [bozza, setBozza] = useState<Componente>(() =>
    iniziale ? structuredClone(iniziale) : componenteTesto()
  )
  const campo = useRef<HTMLTextAreaElement>(null)
  const testo = bozza.testo ?? ''
  const imposta = (patch: Partial<Componente>) =>
    setBozza((b) => ({ ...b, ...patch }))
  const vuoto = testo.trim() === '' && !(bozza.titolo ?? '').trim()
  const troppoLungo = testo.length > TESTO_MASSIMO

  const applica = (s: Strumento) => {
    const el = campo.current
    if (!el) return
    const m = s.applica(el, testo)
    imposta({ testo: m.valore })
    // Dopo il rendering la selezione si rimette sul testo appena inserito, così si continua a scrivere.
    requestAnimationFrame(() => {
      el.focus()
      el.setSelectionRange(m.da, m.a)
    })
  }

  return (
    <>
      <DialogHeader>
        <DialogTitle>{iniziale ? 'Modifica testo' : 'Nuovo testo'}</DialogTitle>
        <DialogDescription>
          Un titolo o una nota per la Dashboard, o la spiegazione di un dato.
          Scrivi con le icone sopra il testo o con la sintassi Markdown.
        </DialogDescription>
      </DialogHeader>

      <div className='grid gap-4'>
        <div className='grid gap-1.5'>
          <Label htmlFor='testo-titolo'>
            Titolo del riquadro (facoltativo)
          </Label>
          <Input
            id='testo-titolo'
            value={bozza.titolo ?? ''}
            onChange={(e) => imposta({ titolo: e.target.value })}
            placeholder='Es. Come leggere questi dati'
          />
        </div>

        <div className='grid gap-1.5'>
          <Label htmlFor='testo-corpo'>Testo</Label>
          <div className='overflow-hidden rounded-md border border-input focus-within:ring-2 focus-within:ring-ring'>
            <div
              role='toolbar'
              aria-label='Formattazione del testo'
              className='flex flex-wrap items-center gap-0.5 border-b border-input bg-table-header px-1.5 py-1'
            >
              {STRUMENTI.map((s) => (
                <Button
                  key={s.id}
                  type='button'
                  variant='ghost'
                  size='icon'
                  className='size-8'
                  aria-label={s.etichetta}
                  title={
                    s.scorciatoia
                      ? `${s.etichetta} (Ctrl/⌘ ${s.scorciatoia})`
                      : s.etichetta
                  }
                  onMouseDown={(e) => e.preventDefault()}
                  onClick={() => applica(s)}
                >
                  {s.icona}
                </Button>
              ))}
            </div>
            <Textarea
              id='testo-corpo'
              ref={campo}
              value={testo}
              onChange={(e) => imposta({ testo: e.target.value })}
              onKeyDown={(e) => {
                if (!(e.metaKey || e.ctrlKey) || e.shiftKey || e.altKey) return
                const s = STRUMENTI.find(
                  (x) => x.scorciatoia?.toLowerCase() === e.key.toLowerCase()
                )
                if (!s) return
                e.preventDefault()
                applica(s)
              }}
              rows={9}
              aria-describedby='testo-conteggio'
              className='min-h-40 resize-y rounded-none border-0 font-mono text-sm shadow-none focus-visible:ring-0'
              placeholder={
                '# Un titolo\n\nUna nota con **grassetto**, *corsivo* e un [link](https://esempio.it).\n\n- primo punto\n- secondo punto'
              }
            />
          </div>
          <p
            id='testo-conteggio'
            className={`text-xs ${troppoLungo ? 'text-destructive' : 'text-muted-foreground'}`}
          >
            {testo.length} / {TESTO_MASSIMO} caratteri
          </p>
        </div>

        <div className='flex items-start gap-2'>
          <Checkbox
            id='testo-senza-riquadro'
            checked={!!bozza.senzaRiquadro}
            onCheckedChange={(c) => imposta({ senzaRiquadro: c === true })}
            className='mt-0.5'
          />
          <div className='grid gap-0.5'>
            <Label htmlFor='testo-senza-riquadro'>Mostra senza riquadro</Label>
            <p className='text-xs text-muted-foreground'>
              Il testo sta direttamente sulla pagina, senza bordo né fascia del
              titolo: adatto a intitolare la Dashboard.
            </p>
          </div>
        </div>

        <div className='grid gap-1.5'>
          <span className='text-sm font-medium'>Anteprima</span>
          {vuoto ? (
            <p className='rounded-md border border-dashed border-border p-4 text-sm text-muted-foreground'>
              Scrivi un testo o un titolo per vedere l'anteprima.
            </p>
          ) : (
            <ComponenteCard
              dato={{ componente: bozza, risultato: null, errore: null }}
            />
          )}
        </div>
      </div>

      <DialogFooter>
        <Button variant='outline' onClick={onChiudi}>
          Annulla
        </Button>
        <Button
          disabled={vuoto || troppoLungo}
          onClick={() =>
            onSalva({ ...bozza, titolo: bozza.titolo?.trim() || null })
          }
        >
          {iniziale ? 'Applica' : 'Aggiungi'}
        </Button>
      </DialogFooter>
    </>
  )
}
