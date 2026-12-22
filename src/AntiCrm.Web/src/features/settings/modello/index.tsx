import { useState } from 'react'
import { Save } from 'lucide-react'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { ContentSection } from '../components/content-section'
import { SezioneModelloAi } from '../diagnostica'
import { AUTOMATICO, Riga, Segreto, useImpostazioniApplicative, useSalvaImpostazioniApplicative } from '../applicazione/condivisi'

export function SettingsModello() {
  return (
    <ContentSection title='Modello AI' desc='Il modello usato da «Profilo aziendale (AI)»: Claude oppure OpenAI o un endpoint compatibile.'>
      <>
        <Modello />
        <div className='mt-6'>
          <SezioneModelloAi />
        </div>
      </>
    </ContentSection>
  )
}

/** Una impostazione per riga; lo stato e la prova di connessione sono nella sezione sotto. */
function Modello() {
  const { data } = useImpostazioniApplicative()
  const salva = useSalvaImpostazioniApplicative()
  const [modifiche, setModifiche] = useState<Record<string, string>>({})
  const campo = (chiave: string, dalServer: string | null | undefined) => modifiche[chiave] ?? dalServer ?? ''
  const imposta = (chiave: string, valore: string) => setModifiche((m) => ({ ...m, [chiave]: valore }))
  const o = data?.origine ?? {}

  return (
    <div className='grid gap-4'>
      <div className='grid gap-4'>
        <Riga id='llm-provider' etichetta='Provider' origine={o['llm.provider']} aiuto='Con «Automatico» si usa Claude se c’è la sua chiave, altrimenti l’endpoint compatibile.'>
          <Select value={campo('llmProvider', data?.llmProvider) || AUTOMATICO} onValueChange={(v) => imposta('llmProvider', v)}>
            <SelectTrigger id='llm-provider' className='w-full max-w-md'>
              <SelectValue />
            </SelectTrigger>
            <SelectContent>
              <SelectItem value={AUTOMATICO}>Automatico (Claude se c’è, altrimenti l’altro)</SelectItem>
              <SelectItem value='anthropic'>Solo Claude (Anthropic)</SelectItem>
              <SelectItem value='openai'>Solo OpenAI o compatibile</SelectItem>
            </SelectContent>
          </Select>
        </Riga>

        <Segreto
          id='anthropic-chiave'
          etichetta='Chiave Anthropic'
          valore={campo('anthropicChiave', '')}
          origine={o['llm.anthropic.chiave']}
          aiuto={`In uso: ${data?.anthropicChiave ?? 'non impostata'}. Scrivere qui sostituisce il valore; per tornare alla variabile d’ambiente svuotare il campo e salvare.`}
          onChange={(v) => imposta('anthropicChiave', v)}
        />

        <Riga id='anthropic-modello' etichetta='Modello Claude' origine={o['llm.anthropic.modello']} aiuto='Vuoto = claude-opus-5-5.'>
          <Input
            id='anthropic-modello'
            className='max-w-md'
            value={campo('anthropicModello', data?.anthropicModello)}
            onChange={(e) => imposta('anthropicModello', e.target.value)}
            placeholder='claude-opus-5-5'
          />
        </Riga>

        <Segreto
          id='openai-chiave'
          etichetta='Chiave OpenAI'
          valore={campo('openAiChiave', '')}
          origine={o['llm.openai.chiave']}
          aiuto={`In uso: ${data?.openAiChiave ?? 'non impostata'}. Scrivere qui sostituisce il valore; per tornare alla variabile d’ambiente svuotare il campo e salvare.`}
          onChange={(v) => imposta('openAiChiave', v)}
        />

        <Riga id='openai-base' etichetta='Endpoint OpenAI o compatibile' origine={o['llm.openai.baseUrl']} aiuto='Compreso di /v1. Vuoto = https://api.openai.com/v1.'>
          <Input
            id='openai-base'
            className='max-w-md'
            value={campo('openAiBaseUrl', data?.openAiBaseUrl)}
            onChange={(e) => imposta('openAiBaseUrl', e.target.value)}
            placeholder='https://api.openai.com/v1'
          />
        </Riga>

        <Riga id='openai-modello' etichetta='Modello OpenAI o compatibile' origine={o['llm.openai.modello']} aiuto='Vuoto = gpt-4o.'>
          <Input
            id='openai-modello'
            className='max-w-md'
            value={campo('openAiModello', data?.openAiModello)}
            onChange={(e) => imposta('openAiModello', e.target.value)}
            placeholder='gpt-4o'
          />
        </Riga>
      </div>

      <div className='flex flex-wrap gap-2'>
        <Button
          onClick={() =>
            salva.mutate({
              llmProvider: campo('llmProvider', data?.llmProvider) === AUTOMATICO ? '' : campo('llmProvider', data?.llmProvider),
              anthropicChiave: modifiche.anthropicChiave ?? null,
              anthropicModello: campo('anthropicModello', data?.anthropicModello),
              openAiChiave: modifiche.openAiChiave ?? null,
              openAiBaseUrl: campo('openAiBaseUrl', data?.openAiBaseUrl),
              openAiModello: campo('openAiModello', data?.openAiModello),
            })
          }
          disabled={salva.isPending}
        >
          <Save />
          Salva
        </Button>
      </div>
    </div>
  )
}
