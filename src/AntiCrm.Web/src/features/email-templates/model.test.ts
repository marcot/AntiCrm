import { describe, expect, it } from 'vitest'
import {
  chiaveSenzaTipo,
  dividiDocumento,
  etichettaTipoGruppo,
  risolviTemplate,
  templatePredefinito,
  type EmailTemplate,
} from './model'

const template = (overrides: Partial<EmailTemplate>): EmailTemplate => ({
  id: 1,
  name: 'Base',
  subject: 'Ciao',
  htmlBody: '<p>Ciao</p>',
  tipoAzienda: null,
  predefinito: true,
  attivo: true,
  version: 1,
  ...overrides,
})

describe('email template model', () => {
  it('resolves contact and company placeholders', () => {
    expect(
      risolviTemplate('{{nome}} {{cognome}} — {{azienda}} ({{email}})', {
        nome: 'Ada',
        cognome: 'Lovelace',
        azienda: 'Analytical Engines',
        email: 'ada@example.com',
      })
    ).toBe('Ada Lovelace — Analytical Engines (ada@example.com)')
  })

  it('capitalizes each word of contact names while resolving placeholders', () => {
    expect(
      risolviTemplate('{{nome}} {{cognome}}', {
        nome: 'MARIO LUIGI',
        cognome: "DELL'ORTO",
      })
    ).toBe("Mario Luigi Dell'Orto")
  })

  it('prefers a classified default, then the generic default', () => {
    expect(
      templatePredefinito(
        [template({ id: 1 }), template({ id: 2, tipoAzienda: 'Agenzia' })],
        'Agenzia'
      )?.id
    ).toBe(2)
    expect(
      templatePredefinito(
        [
          template({ id: 1 }),
          template({ id: 2, tipoAzienda: 'Agenzia', predefinito: false }),
        ],
        'Agenzia'
      )?.id
    ).toBe(2)
    expect(
      templatePredefinito(
        [template({ id: 1 }), template({ id: 2, tipoAzienda: 'Agenzia' })],
        'SoftwareHouse'
      )?.id
    ).toBe(1)
  })
})

describe('dividiDocumento', () => {
  it('separa testa, corpo e coda di un documento completo', () => {
    const html =
      '<!doctype html><html><head><style>p{}</style></head><body class="a"><p>Ciao</p></body></html>'
    const { testa, corpo, coda } = dividiDocumento(html)
    expect(corpo).toBe('<p>Ciao</p>')
    expect(testa + corpo + coda).toBe(html)
  })

  it('tratta un frammento come tutto corpo', () => {
    expect(dividiDocumento('<p>Ciao</p>')).toEqual({
      testa: '',
      corpo: '<p>Ciao</p>',
      coda: '',
    })
  })
})

describe('etichettaTipoGruppo', () => {
  it('traduce i tipi noti e lascia invariati gli altri', () => {
    expect(etichettaTipoGruppo('SoftwareHouse')).toBe('Software House')
    expect(etichettaTipoGruppo(chiaveSenzaTipo)).toBe('_nessuno')
  })
})
