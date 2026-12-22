import { describe, expect, it } from 'vitest'
import type { RigaConfronto } from './api'
import {
  campiPredefiniti,
  etichettaInvio,
  messaggioEsito,
  puoCreare,
  righeCheCancellano,
} from './confronto'

const riga = (
  destinazione: string,
  esito: RigaConfronto['esito']
): RigaConfronto => ({
  destinazione,
  etichetta: destinazione,
  valoreAntiCrm: 'x',
  valoreOdoo: 'y',
  esito,
})

describe('selezione dei campi nel confronto con Odoo', () => {
  it('seleziona di default i valori diversi e quelli nuovi, mai i vuoti che cancellerebbero un dato', () => {
    const righe = [
      riga('phone', 'diverso'),
      riga('website', 'uguale'),
      riga('city', 'vuotoInAntiCrm'),
      riga('name', 'nuovo'),
    ]

    expect(campiPredefiniti(righe)).toEqual(['phone', 'name'])
  })

  it('segnala le righe che svuoterebbero un campo in Odoo', () => {
    const righe = [riga('phone', 'diverso'), riga('city', 'vuotoInAntiCrm')]

    expect(righeCheCancellano(righe).map((r) => r.destinazione)).toEqual([
      'city',
    ])
  })

  it('crea il partner solo se il nome è tra i campi scelti', () => {
    expect(puoCreare(['phone'])).toBe(false)
    expect(puoCreare(['phone', 'name'])).toBe(true)
  })
})

describe('pulsante e messaggio della scrittura verso Odoo', () => {
  const base = {
    creazione: false,
    campi: 0,
    creaContatto: false,
    note: false,
    campiContatto: 0,
  }

  it("elenca quello che l'aggiornamento scriverà", () => {
    expect(etichettaInvio({ ...base, campi: 2 })).toBe(
      'Aggiorna 2 campi in Odoo'
    )
    expect(etichettaInvio({ ...base, campi: 1 })).toBe(
      'Aggiorna 1 campo in Odoo'
    )
    expect(etichettaInvio({ ...base, note: true })).toBe(
      'Aggiungi le note in Odoo'
    )
    expect(
      etichettaInvio({ ...base, campi: 2, note: true, campiContatto: 1 })
    ).toBe('Aggiorna 2 campi e 1 campo del contatto e aggiungi le note in Odoo')
    expect(etichettaInvio({ ...base, creaContatto: true })).toBe(
      'Crea il contatto principale in Odoo'
    )
    expect(etichettaInvio({ ...base, note: true, creaContatto: true })).toBe(
      'Aggiungi le note e crea il contatto in Odoo'
    )
  })

  it('in creazione indica i campi e il contatto', () => {
    expect(etichettaInvio({ ...base, creazione: true, campi: 3 })).toBe(
      'Crea in Odoo con 3 campi'
    )
    expect(
      etichettaInvio({ ...base, creazione: true, campi: 3, creaContatto: true })
    ).toBe('Crea azienda e contatto in Odoo con 3 campi')
    expect(etichettaInvio({ ...base, creazione: true, campi: 1 })).toBe(
      'Crea in Odoo con 1 campo'
    )
  })

  it("riassume l'esito della scrittura", () => {
    expect(
      messaggioEsito({ creato: false, scritti: 2, contattoCreato: null })
    ).toBe('2 campi aggiornati in Odoo')
    expect(
      messaggioEsito({ creato: false, scritti: 1, contattoCreato: null })
    ).toBe('1 campo aggiornato in Odoo')
    expect(
      messaggioEsito({
        creato: false,
        scritti: 0,
        contattoCreato: null,
        noteScritte: true,
        contattoAggiornato: 2,
      })
    ).toBe('Note aggiunte e contatto principale aggiornato in Odoo')
    expect(
      messaggioEsito({ creato: false, scritti: 0, contattoCreato: 7 })
    ).toBe('Contatto principale creato in Odoo')
    expect(
      messaggioEsito({ creato: true, scritti: 3, contattoCreato: 7 })
    ).toBe('Azienda e contatto principale creati in Odoo')
  })
})
