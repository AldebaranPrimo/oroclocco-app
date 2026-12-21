// Utilità comuni alle pagine: formato e lettura di importi e tariffe, dicitura del forfait, nomi di clienti e progetti
// con la denominazione completa, ordinamento dei testi, colori di clienti e progetti, avviso di errore e azioni sul
// servizio che tengono fermi i pulsanti finché non finiscono. Formati, lettura dei numeri e ordinamento seguono la lingua
// attiva (i18n.ts), letta a ogni chiamata.
import { ref, type Ref } from 'vue'
import { useToast } from 'openvue/usetoast'
import type { Project } from './api'
import { i18n, intlLocale } from './i18n'

const numberFormats = new Map<string, Intl.NumberFormat>()

/** Formattatore di numeri per la lingua attiva e le opzioni date, creato una volta sola. */
function numberFormat(options: Intl.NumberFormatOptions): Intl.NumberFormat {
  const locale = intlLocale()
  const key = `${locale}|${JSON.stringify(options)}`
  let format = numberFormats.get(key)
  if (!format) {
    format = new Intl.NumberFormat(locale, options)
    numberFormats.set(key, format)
  }
  return format
}

// Senza «useGrouping» l'italiano non separa le migliaia sotto le 10.000: 3125,00 invece di 3.125,00 come nel file.
const AMOUNT_OPTIONS: Intl.NumberFormatOptions = { minimumFractionDigits: 2, maximumFractionDigits: 2, useGrouping: true }
const QUANTITY_OPTIONS: Intl.NumberFormatOptions = { maximumFractionDigits: 2 }

/** Importo in euro, per esempio 3.125,00 € in italiano, €3,125.00 in inglese. */
export const formatAmount = (amount: number): string => i18n.global.t('common.money', { amount: numberFormat(AMOUNT_OPTIONS).format(amount) })

/** Centesimi in euro senza simbolo, per esempio 50,00. */
export const formatCents = (cents: number): string => numberFormat(AMOUNT_OPTIONS).format(cents / 100)

/** Tariffa oraria da centesimi a euro, per esempio 62,50 €/h; vuota se manca. */
export const formatRate = (cents: number | null): string =>
  (cents === null ? '' : i18n.global.t('common.ratePerHour', { amount: formatCents(cents) }))

/** Separatori delle migliaia e dei decimali della lingua attiva: in italiano «.» e «,», in inglese «,» e «.». */
function separators(): { group: string; decimal: string } {
  const parts = numberFormat({ useGrouping: true }).formatToParts(12345.6)
  return {
    group: parts.find((part) => part.type === 'group')?.value ?? ',',
    decimal: parts.find((part) => part.type === 'decimal')?.value ?? '.',
  }
}

const escapeRegExp = (text: string) => text.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')

/**
 * Numero scritto da chi usa l'interfaccia, letto secondo la lingua attiva: null se il testo è vuoto, NaN se non è un numero
 * o se è ambiguo (chi mostra il campo dice t('common.invalidNumber')). Con cents il risultato è in centesimi, come si
 * salvano importi e tariffe. Regola, scritta per l'italiano (in inglese i due separatori si scambiano):
 * - con il solo separatore dei decimali, una volta: «62,50» → 62,5;
 * - con le migliaia, solo a gruppi di tre cifre e solo se c'è anche la virgola dei decimali: «1.250,50» → 1250,5;
 * - con il solo punto, una volta, dove non può separare le migliaia, il punto vale come decimale (abitudine del
 *   tastierino numerico): «62.5», «62.50», «0.500», «1234.5» → numero con la virgola;
 * - con il solo punto dove può separare le migliaia (1-3 cifre davanti, senza zero iniziale, e 3 dopo) il numero è
 *   ambiguo e si rifiuta: «1.250» può essere 1250 o 1,25; così in inglese «1,200» non diventa mai 1,20 per sbaglio;
 * - ogni altra forma (lettere, spazi, separatori ripetuti o fuori posto) si rifiuta.
 * Il segno meno in testa è ammesso; le regole sui valori (per esempio una tariffa non negativa) restano al servizio.
 */
export function parseDecimal(text: string, cents = false): number | null {
  const trimmed = text.trim()
  if (trimmed === '') return null
  const { group, decimal } = separators()
  const g = escapeRegExp(group)
  const d = escapeRegExp(decimal)
  let normalized: string | null = null
  if (new RegExp(`^-?\\d+(${d}\\d+)?$`).test(trimmed)) {
    normalized = trimmed.replace(decimal, '.')
  } else if (new RegExp(`^-?\\d{1,3}(${g}\\d{3})+${d}\\d+$`).test(trimmed)) {
    normalized = trimmed.split(group).join('').replace(decimal, '.')
  } else {
    const single = new RegExp(`^-?(\\d+)${g}(\\d+)$`).exec(trimmed)
    // Potrebbe essere un separatore delle migliaia solo con 1-3 cifre davanti, senza zero iniziale, e 3 cifre dopo.
    const couldBeGrouping = single !== null && single[1].length <= 3 && !single[1].startsWith('0') && single[2].length === 3
    if (single && !couldBeGrouping) normalized = trimmed.replace(group, '.')
  }
  if (normalized === null) return Number.NaN
  const value = Number(normalized)
  return cents ? Math.round(value * 100) : value
}

/**
 * Dicitura breve del forfait di un progetto, nella lingua attiva: «forfait: 5 giornate · 2.000,00 €», senza quantità
 * «forfait · 2.000,00 €».
 */
export function fixedSummary(project: Project): string {
  const { t } = i18n.global
  const amount = project.fixedAmountCents === null ? '' : t('common.fixed.amountSuffix', { amount: formatAmount(project.fixedAmountCents / 100) })
  if (project.fixedQuantity === null) return `${t('common.fixed.plain')}${amount}`
  const single = project.fixedQuantity === 1
  const unit = project.fixedUnit === 'HOURS'
    ? t(single ? 'common.fixed.hour' : 'common.fixed.hours')
    : t(single ? 'common.fixed.day' : 'common.fixed.days')
  return `${t('common.fixed.quantity', { quantity: numberFormat(QUANTITY_OPTIONS).format(project.fixedQuantity), unit })}${amount}`
}

/** Nome di un cliente nei raggruppamenti; null indica le voci senza cliente. */
export const clientLabel = (name: string | null): string => name ?? i18n.global.t('common.noClient')

/** Sigla e denominazione completa insieme, «SIGLA — Denominazione»; la sola sigla se la denominazione manca. */
export const fullLabel = (name: string, fullName: string | null | undefined): string => (fullName ? `${name} — ${fullName}` : name)

const collators = new Map<string, Intl.Collator>()

/** Confronto di due testi per ordinarli secondo la lingua attiva (accenti e maiuscole come in un dizionario). */
export function compareText(a: string, b: string): number {
  const locale = intlLocale()
  let collator = collators.get(locale)
  if (!collator) {
    collator = new Intl.Collator(locale)
    collators.set(locale, collator)
  }
  return collator.compare(a, b)
}

/** Grigio delle voci senza progetto e di ciò che non ha un colore valido. */
export const NEUTRAL_COLOR = '#7A849B'

/** Colore nella forma '#RRGGBB' in maiuscolo, come lo leggono le prove; il grigio neutro se manca o non è valido. */
export const colorOrNeutral = (color: string | null | undefined): string =>
  (color && /^#[0-9a-f]{6}$/i.test(color) ? color.toUpperCase() : NEUTRAL_COLOR)

/** Vero se i due colori sono lo stesso, senza badare a maiuscole e minuscole ('' vale «nessun colore»). */
export const sameColor = (a: string, b: string): boolean => a.toLowerCase() === b.toLowerCase()

/** Voce di una tendina: l'id e la scritta su cui si cerca; personal mostra la casetta dei progetti personali. */
export interface Choice { id: number; label: string; personal?: boolean }

/** Funzione che mostra un errore in un avviso in basso a destra; va chiamata dentro il setup di un componente. */
export function useFailureToast(): (failure: unknown) => void {
  const toast = useToast()
  return (failure) => toast.add({
    severity: 'error',
    summary: i18n.global.t('common.failure'),
    detail: failure instanceof Error ? failure.message : String(failure),
    life: 7000,
  })
}

/**
 * Azioni sul servizio con i pulsanti fermi finché sono in corso: busy è vero durante l'azione, perform restituisce false
 * se l'azione è fallita, dopo averlo mostrato con l'avviso di errore. Va chiamata dentro il setup di un componente.
 */
export function useBusyAction(): { busy: Ref<boolean>; perform: (action: () => Promise<unknown>) => Promise<boolean>; reportFailure: (failure: unknown) => void } {
  const reportFailure = useFailureToast()
  const busy = ref(false)
  async function perform(action: () => Promise<unknown>): Promise<boolean> {
    busy.value = true
    try {
      await action()
      return true
    } catch (failure) {
      reportFailure(failure)
      return false
    } finally {
      busy.value = false
    }
  }
  return { busy, perform, reportFailure }
}
