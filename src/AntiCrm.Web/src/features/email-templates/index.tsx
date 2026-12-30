import { useCallback, useEffect, useRef, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import {
  Bold,
  Copy,
  Eye,
  Italic,
  Link2,
  List,
  Monitor,
  Edit3,
  Mail,
  Plus,
  Smartphone,
  Star,
  Trash2,
  Underline,
} from 'lucide-react'
import { toast } from 'sonner'
import { api, errorMessage } from '@/lib/api'
import { Button } from '@/components/ui/button'
import {
  Card,
  CardContent,
  CardDescription,
  CardHeader,
  CardTitle,
} from '@/components/ui/card'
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
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from '@/components/ui/select'
import { Switch } from '@/components/ui/switch'
import { Tabs, TabsList, TabsTrigger } from '@/components/ui/tabs'
import { Textarea } from '@/components/ui/textarea'
import { gestisciInvioConBr } from './editor-html-a-capo'
import {
  dividiDocumento,
  etichetteTipoAzienda,
  tipiAzienda,
  type EmailTemplate,
  type TemplateDraft,
} from './model'
import { sanitizzaHtml, urlLinkConsentito } from './sanitizza'

const nuovoTemplate: TemplateDraft = {
  name: '',
  subject: '',
  htmlBody: 'Buongiorno {{nome}},<br>...',
  tipoAzienda: null,
  predefinito: false,
  attivo: true,
}

/** Authenticated CRUD screen for the current user's email templates. */
export function EmailTemplatesPage() {
  const qc = useQueryClient()
  const [editor, setEditor] = useState<EmailTemplate | 'new' | null>(null)
  const { data: templates = [], isLoading } = useQuery({
    queryKey: ['email-templates'],
    queryFn: async () =>
      (await api.get<EmailTemplate[]>('/email-templates')).data,
  })
  const save = useMutation({
    mutationFn: async (
      draft: TemplateDraft & { id?: number; version?: number }
    ) =>
      draft.id
        ? (await api.put<EmailTemplate>(`/email-templates/${draft.id}`, draft))
            .data
        : (await api.post<EmailTemplate>('/email-templates', draft)).data,
    onSuccess: () => {
      toast.success('Template salvato')
      setEditor(null)
      qc.invalidateQueries({ queryKey: ['email-templates'] })
    },
    onError: (error) => toast.error(errorMessage(error)),
  })
  const duplicate = useMutation({
    mutationFn: async (template: EmailTemplate) =>
      (
        await api.post<EmailTemplate>('/email-templates', {
          name: `${template.name} (copia)`,
          subject: template.subject,
          htmlBody: template.htmlBody,
          tipoAzienda: template.tipoAzienda,
          predefinito: false,
          attivo: template.attivo,
        })
      ).data,
    onSuccess: () => {
      toast.success('Template duplicato')
      qc.invalidateQueries({ queryKey: ['email-templates'] })
    },
    onError: (error) => toast.error(errorMessage(error)),
  })
  const remove = useMutation({
    mutationFn: async (id: number) => api.delete(`/email-templates/${id}`),
    onSuccess: () => {
      toast.success('Template eliminato')
      qc.invalidateQueries({ queryKey: ['email-templates'] })
    },
    onError: (error) => toast.error(errorMessage(error)),
  })

  const editTemplate = editor === 'new' ? nuovoTemplate : editor
  return (
    <div className='grid gap-5'>
      <div className='flex flex-wrap items-start justify-between gap-3'>
        <div>
          <h2 className='text-xl font-semibold tracking-tight'>
            Template email personali
          </h2>
          <p className='text-sm text-muted-foreground'>
            Prepara messaggi riutilizzabili per tipo di azienda. I template
            restano privati al tuo account.
          </p>
        </div>
        <Button onClick={() => setEditor('new')}>
          <Plus /> Nuovo template
        </Button>
      </div>
      {isLoading ? (
        <p className='text-sm text-muted-foreground'>Caricamento…</p>
      ) : null}
      {!isLoading && templates.length === 0 ? (
        <Card className='border-dashed'>
          <CardContent className='flex flex-col items-center gap-3 py-12 text-center'>
            <Mail className='size-8 text-muted-foreground' />
            <p className='font-medium'>Nessun template personale</p>
            <p className='max-w-md text-sm text-muted-foreground'>
              Crea il primo modello per partire più velocemente dalle schede
              Contatto.
            </p>
          </CardContent>
        </Card>
      ) : null}
      <div className='grid gap-3'>
        {templates.map((template) => (
          <Card
            key={template.id}
            className={!template.attivo ? 'opacity-65' : undefined}
          >
            <CardHeader className='gap-3 sm:grid-cols-[1fr_auto]'>
              <div className='min-w-0'>
                <CardTitle className='flex flex-wrap items-center gap-2 text-base'>
                  {template.name}
                  {template.predefinito ? (
                    <span className='inline-flex items-center gap-1 text-xs font-normal text-amber-600'>
                      <Star className='size-3 fill-current' /> Predefinito
                    </span>
                  ) : null}
                  {!template.attivo ? (
                    <span className='text-xs font-normal text-muted-foreground'>
                      Inattivo
                    </span>
                  ) : null}
                </CardTitle>
                <CardDescription className='mt-1 flex flex-wrap gap-x-3 gap-y-1'>
                  <span>
                    {template.tipoAzienda
                      ? etichetteTipoAzienda[template.tipoAzienda]
                      : 'Tutti i tipi'}
                  </span>
                  <span className='truncate'>{template.subject}</span>
                </CardDescription>
              </div>
              <div className='flex items-center gap-1'>
                <Button
                  variant='ghost'
                  size='icon'
                  onClick={() => setEditor(template)}
                  aria-label={`Modifica ${template.name}`}
                >
                  <Edit3 />
                </Button>
                <Button
                  variant='ghost'
                  size='icon'
                  disabled={duplicate.isPending}
                  onClick={() => duplicate.mutate(template)}
                  aria-label={`Duplica ${template.name}`}
                  title='Duplica'
                >
                  <Copy />
                </Button>
                <Button
                  variant='ghost'
                  size='icon'
                  onClick={() => {
                    if (window.confirm(`Eliminare ${template.name}?`))
                      remove.mutate(template.id)
                  }}
                  aria-label={`Elimina ${template.name}`}
                >
                  <Trash2 />
                </Button>
              </div>
            </CardHeader>
            <CardContent className='flex items-center border-t pt-4 text-sm'>
              <span className='ml-auto flex items-center gap-2'>
                Attivo{' '}
                <Switch
                  checked={template.attivo}
                  onCheckedChange={(checked) =>
                    save.mutate({ ...template, attivo: checked })
                  }
                />
              </span>
            </CardContent>
          </Card>
        ))}
      </div>
      <TemplateEditor
        key={editor === 'new' ? 'new' : (editor?.id ?? 'closed')}
        value={editTemplate}
        open={editor !== null}
        pending={save.isPending}
        onOpenChange={(open) => {
          if (!open) setEditor(null)
        }}
        onSave={(draft) =>
          save.mutate(
            editor === 'new'
              ? draft
              : { ...draft, id: editor?.id, version: editor?.version }
          )
        }
      />
    </div>
  )
}

function TemplateEditor({
  value,
  open,
  pending,
  onOpenChange,
  onSave,
}: {
  value: TemplateDraft | EmailTemplate | null
  open: boolean
  pending: boolean
  onOpenChange: (open: boolean) => void
  onSave: (draft: TemplateDraft) => void
}) {
  const [draft, setDraft] = useState<TemplateDraft>(() =>
    value
      ? {
          name: value.name,
          subject: value.subject,
          htmlBody: value.htmlBody,
          tipoAzienda: value.tipoAzienda,
          predefinito: value.predefinito,
          attivo: value.attivo,
        }
      : nuovoTemplate
  )
  const [mode, setMode] = useState<'visual' | 'html'>('visual')
  const [previewMode, setPreviewMode] = useState<'desktop' | 'mobile'>(
    'desktop'
  )
  // Il contenuto del Dialog viene montato dopo il primo render: il corpo si scrive nell'editor quando l'elemento
  // viene davvero collegato (callback ref stabile), sia all'apertura sia al ritorno alla modalità Visuale.
  const visualEl = useRef<HTMLDivElement | null>(null)
  const draftCorrente = useRef(draft)
  useEffect(() => {
    draftCorrente.current = draft
  }, [draft])
  const montaVisuale = useCallback((el: HTMLDivElement | null) => {
    visualEl.current = el
    if (el)
      el.innerHTML = sanitizzaHtml(
        dividiDocumento(draftCorrente.current.htmlBody).corpo
      )
  }, [])

  // Si aggiorna l'HTML solo dopo una modifica reale: il DOM normalizza il markup (es. aggiunge <tbody>),
  // quindi senza modifiche l'HTML del template resta identico all'originale.
  const aggiornaDalVisuale = () => {
    const el = visualEl.current
    if (!el) return
    setDraft((d) => {
      const { testa, coda } = dividiDocumento(d.htmlBody)
      return { ...d, htmlBody: testa + el.innerHTML + coda }
    })
  }

  const runCommand = (command: string, value?: string) => {
    visualEl.current?.focus()
    document.execCommand(command, false, value)
    aggiornaDalVisuale()
  }

  // Solo anteprima: come nella bozza Outlook, la firma dell'utente segue il corpo e non viene salvata nel template.
  const { data: office365 } = useQuery({
    queryKey: ['auth', 'office365'],
    queryFn: async () =>
      (await api.get<{ firma?: string | null }>('/email')).data,
  })
  const firma = office365?.firma?.trim() ? office365.firma : ''
  const anteprimaHtml = (() => {
    if (!firma) return draft.htmlBody
    const { testa, corpo, coda } = dividiDocumento(draft.htmlBody)
    return `${testa}${corpo}<br>${firma}${coda}`
  })()

  const previewWidth = previewMode === 'mobile' ? 'max-w-[390px]' : 'w-full'

  return (
    <Dialog open={open} onOpenChange={onOpenChange}>
      <DialogContent className='flex h-[96vh] w-[98vw] max-w-none flex-col overflow-hidden sm:max-w-[98vw]'>
        <DialogHeader>
          <DialogTitle>
            {value && 'id' in value ? 'Modifica template' : 'Nuovo template'}
          </DialogTitle>
          <DialogDescription>
            Usa i segnaposto <code>{'{{nome}}'}</code>,{' '}
            <code>{'{{cognome}}'}</code>, <code>{'{{azienda}}'}</code> e{' '}
            <code>{'{{email}}'}</code>. L’HTML viene salvato e usato così com’è,
            senza aggiunte; vengono rimossi solo script e markup non sicuro.
          </DialogDescription>
        </DialogHeader>
        <div className='grid min-h-0 flex-1 gap-4 overflow-y-auto py-2 xl:grid-cols-2 xl:overflow-hidden'>
          <div className='grid content-start gap-4 xl:overflow-y-auto xl:pr-2'>
            <div className='grid gap-3 sm:grid-cols-2'>
              <div className='grid gap-1.5'>
                <Label htmlFor='template-name'>Nome</Label>
                <Input
                  id='template-name'
                  value={draft.name}
                  onChange={(e) => setDraft({ ...draft, name: e.target.value })}
                />
              </div>
              <div className='grid gap-1.5'>
                <Label htmlFor='template-type'>Tipo azienda</Label>
                <Select
                  value={draft.tipoAzienda ?? 'generico'}
                  onValueChange={(v) =>
                    setDraft({
                      ...draft,
                      tipoAzienda:
                        v === 'generico'
                          ? null
                          : (v as TemplateDraft['tipoAzienda']),
                    })
                  }
                >
                  <SelectTrigger id='template-type'>
                    <SelectValue />
                  </SelectTrigger>
                  <SelectContent>
                    <SelectItem value='generico'>Tutti i tipi</SelectItem>
                    {tipiAzienda.map((tipo) => (
                      <SelectItem key={tipo} value={tipo}>
                        {etichetteTipoAzienda[tipo]}
                      </SelectItem>
                    ))}
                  </SelectContent>
                </Select>
              </div>
            </div>
            <div className='grid gap-1.5'>
              <Label htmlFor='template-subject'>Oggetto</Label>
              <Input
                id='template-subject'
                value={draft.subject}
                onChange={(e) =>
                  setDraft({ ...draft, subject: e.target.value })
                }
              />
            </div>
            <div className='grid gap-1.5'>
              <div className='flex flex-wrap items-center justify-between gap-2'>
                <Label>Corpo email</Label>
                <Tabs
                  value={mode}
                  onValueChange={(value) => setMode(value as typeof mode)}
                >
                  <TabsList aria-label='Modalità editor'>
                    <TabsTrigger value='visual'>Visuale</TabsTrigger>
                    <TabsTrigger value='html'>HTML</TabsTrigger>
                  </TabsList>
                </Tabs>
              </div>
              {mode === 'visual' ? (
                <div className='overflow-hidden rounded-md border bg-white'>
                  <div className='flex flex-wrap items-center gap-1 border-b bg-muted/30 p-2'>
                    <EditorTool
                      label='Grassetto'
                      onClick={() => runCommand('bold')}
                    >
                      <Bold />
                    </EditorTool>
                    <EditorTool
                      label='Corsivo'
                      onClick={() => runCommand('italic')}
                    >
                      <Italic />
                    </EditorTool>
                    <EditorTool
                      label='Sottolineato'
                      onClick={() => runCommand('underline')}
                    >
                      <Underline />
                    </EditorTool>
                    <span
                      className='mx-1 h-5 w-px bg-border'
                      aria-hidden='true'
                    />
                    <EditorTool
                      label='Elenco puntato'
                      onClick={() => runCommand('insertUnorderedList')}
                    >
                      <List />
                    </EditorTool>
                    <EditorTool
                      label='Inserisci link'
                      onClick={() => {
                        const url = window.prompt('URL del link')
                        if (url && urlLinkConsentito(url))
                          runCommand('createLink', url.trim())
                      }}
                    >
                      <Link2 />
                    </EditorTool>
                  </div>
                  <div
                    ref={montaVisuale}
                    contentEditable
                    role='textbox'
                    aria-label='Editor visuale del corpo email'
                    aria-multiline='true'
                    className='min-h-[45vh] overflow-auto p-4 text-sm leading-6 outline-none focus-visible:ring-2 focus-visible:ring-ring'
                    onKeyDown={(event) => {
                      if (gestisciInvioConBr(event)) aggiornaDalVisuale()
                    }}
                    onInput={aggiornaDalVisuale}
                    suppressContentEditableWarning
                  />
                </div>
              ) : (
                <Textarea
                  id='template-body'
                  className='min-h-[45vh] font-mono text-xs'
                  value={draft.htmlBody}
                  onChange={(e) =>
                    setDraft({ ...draft, htmlBody: e.target.value })
                  }
                />
              )}
              <p className='text-xs text-muted-foreground'>
                L’HTML non viene modificato dal server: vengono rimossi solo
                script, iframe e gestori di eventi.
              </p>
            </div>
            <div className='flex flex-wrap gap-5 text-sm'>
              <label className='flex items-center gap-2'>
                <Checkbox
                  checked={draft.predefinito}
                  onCheckedChange={(checked) =>
                    setDraft({ ...draft, predefinito: checked === true })
                  }
                />{' '}
                Predefinito per questo tipo
              </label>
              <label className='flex items-center gap-2'>
                <Checkbox
                  checked={draft.attivo}
                  onCheckedChange={(checked) =>
                    setDraft({ ...draft, attivo: checked === true })
                  }
                />{' '}
                Attivo
              </label>
            </div>
          </div>
          <div className='flex min-h-0 flex-col rounded-md border bg-muted/30 p-4'>
            <div className='mb-2 flex flex-wrap items-center justify-between gap-2'>
              <p className='flex items-center gap-2 text-xs font-medium tracking-wide text-muted-foreground uppercase'>
                <Eye className='size-3.5' /> Anteprima email
                {firma ? ' (con firma)' : ''}
              </p>
              <div className='flex gap-1'>
                <Button
                  type='button'
                  variant={previewMode === 'desktop' ? 'secondary' : 'ghost'}
                  size='sm'
                  onClick={() => setPreviewMode('desktop')}
                >
                  <Monitor /> Desktop
                </Button>
                <Button
                  type='button'
                  variant={previewMode === 'mobile' ? 'secondary' : 'ghost'}
                  size='sm'
                  onClick={() => setPreviewMode('mobile')}
                >
                  <Smartphone /> Mobile
                </Button>
              </div>
            </div>
            <div className='flex min-h-0 flex-1 justify-center overflow-auto rounded border bg-white p-2'>
              <iframe
                title='Anteprima template'
                sandbox=''
                srcDoc={anteprimaHtml}
                className={`h-full min-h-[60vh] ${previewWidth} border-0`}
              />
            </div>
          </div>
        </div>
        <DialogFooter>
          <Button variant='outline' onClick={() => onOpenChange(false)}>
            Annulla
          </Button>
          <Button
            disabled={
              pending ||
              !draft.name.trim() ||
              !draft.subject.trim() ||
              !draft.htmlBody.trim()
            }
            onClick={() => onSave(draft)}
          >
            {pending ? 'Salvataggio…' : 'Salva template'}
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}

function EditorTool({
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
