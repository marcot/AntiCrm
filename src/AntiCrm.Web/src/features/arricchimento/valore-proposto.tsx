import { TestoConLink } from '@/components/testo-con-link'
import { datiNuovoContatto, valoreLeggibile } from './api'

/** Mostra il referente proposto con il nome collegato al profilo LinkedIn trovato. */
export function ValoreProposto({
  campo,
  valore,
}: {
  campo: string
  valore: string | null
}) {
  const referente =
    campo === 'nuovo-contatto' ? datiNuovoContatto(valore) : null
  if (!referente) return <TestoConLink testo={valoreLeggibile(campo, valore)} />

  const profilo =
    referente.linkedIn &&
    /^https?:\/\/(?:[^/]+\.)?linkedin\.com\/in\//i.test(referente.linkedIn)
      ? referente.linkedIn
      : null
  return (
    <>
      {profilo ? (
        <a
          href={profilo}
          target='_blank'
          rel='noreferrer'
          className='text-primary hover:underline'
        >
          {referente.nomeCompleto}
        </a>
      ) : (
        referente.nomeCompleto
      )}
      {referente.ruolo && ` · ${referente.ruolo}`}
    </>
  )
}
