import { Link } from '@tanstack/react-router'
import { AlertTriangle } from 'lucide-react'
import { formatDataOra } from '@/lib/format'
import { useMe } from '@/stores/auth-store'
import { Alert, AlertDescription, AlertTitle } from '@/components/ui/alert'
import { useAnomaliaSharePoint, useStatoSharePoint } from './api'

/**
 * Avviso in Home quando il foglio condiviso su SharePoint non è aggiornato. Gli utenti vedono solo che i dati in AntiCRM
 * sono corretti e il foglio no; l'amministratore vede anche il motivo e cosa fare.
 */
export function AvvisoSharePoint() {
  const me = useMe()
  const { data } = useAnomaliaSharePoint()
  if (!data?.anomalia) return null
  return me?.isAdmin ? <AvvisoAdmin dal={data.dal} /> : <AvvisoUtente dal={data.dal} />
}

function AvvisoUtente({ dal }: { dal: string | null }) {
  return (
    <Alert>
      <AlertTriangle />
      <AlertTitle>Il foglio condiviso su SharePoint non è aggiornato</AlertTitle>
      <AlertDescription>
        {dal ? `Non si aggiorna dal ${formatDataOra(dal)}. ` : ''}I dati in AntiCRM sono corretti: se ti servono quelli più recenti, consultali qui. Gli
        amministratori sono stati avvisati.
      </AlertDescription>
    </Alert>
  )
}

function AvvisoAdmin({ dal }: { dal: string | null }) {
  const { data } = useStatoSharePoint()
  const s = data?.stato
  return (
    <Alert variant='destructive'>
      <AlertTriangle />
      <AlertTitle>La pubblicazione su SharePoint si è fermata</AlertTitle>
      <AlertDescription>
        {s?.motivo ?? (s?.inRitardo ? 'Il controllo periodico è fermo da troppo tempo.' : 'Il foglio condiviso non è aggiornato.')}
        {dal ? ` Dal ${formatDataOra(dal)}.` : ''}{' '}
        <Link to='/setup/sharepoint' className='font-medium underline underline-offset-4'>
          {s?.azione ?? 'Apri Impostazioni › SharePoint'}
        </Link>
      </AlertDescription>
    </Alert>
  )
}
