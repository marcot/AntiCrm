import { useState } from 'react'
import { useNavigate } from '@tanstack/react-router'
import { useI18n } from '@/i18n/provider'
import { Plus } from 'lucide-react'
import { Button } from '@/components/ui/button'
import { AzioniArricchimento } from '@/features/arricchimento/azioni'
import { AggiornamentoMassivoDialog } from '@/features/entita/aggiornamento-massivo'
import { EliminaSelezione } from '@/features/entita/elimina-selezione'
import { EntityList } from '@/features/entita/entity-list'
import type { ListSearch } from '@/features/entita/query-state'
import { NuovoContattoDialog } from './nuovo'

export function ContattiList({
  search,
  onSearch,
}: {
  search: ListSearch
  onSearch: (s: ListSearch) => void
}) {
  const { t } = useI18n()
  const navigate = useNavigate()
  const [nuovo, setNuovo] = useState(false)
  return (
    <>
      <EntityList
        entita='Contatto'
        titolo={t('nav.contacts')}
        descrizione={t('contacts.description')}
        search={search}
        onSearch={onSearch}
        azioniTitolo={
          <Button onClick={() => setNuovo(true)}>
            <Plus />
            {t('contacts.new')}
          </Button>
        }
        azioniMassa={(sel, n, pulisci) => (
          <>
            <AggiornamentoMassivoDialog
              entita='Contatto'
              selezione={sel}
              n={n}
            />
            <AzioniArricchimento entita='Contatto' selezione={sel} n={n} />
            <EliminaSelezione
              url='/contatti/cancella-massa'
              selezione={sel}
              n={n}
              onDone={pulisci}
              invalida={[['lista'], ['azienda']]}
              conferma={(count) => t('contacts.confirmDeleteMany', { count })}
              esito={(count) => t('contacts.deletedMany', { count })}
            />
          </>
        )}
      />
      <NuovoContattoDialog
        open={nuovo}
        onOpenChange={setNuovo}
        onCreated={(contatto) =>
          navigate({
            to: '/contacts/$id',
            params: { id: String(contatto.id) },
          })
        }
      />
    </>
  )
}
