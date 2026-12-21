// Utilità di data e ora nel fuso dell'utente, quello del servizio (impostazioni lette da i18n.ts), e formato delle durate.
// I formati di date leggono la lingua attiva e il fuso a ogni chiamata, così seguono un cambio di impostazioni; i
// formattatori di Intl, costosi da creare, si tengono in una piccola raccolta per lingua, fuso e opzioni.
import { i18n, intlLocale, timeZone } from './i18n'

const formatters = new Map<string, Intl.DateTimeFormat>()

/** Formattatore di Intl per lingua e opzioni date, creato una volta sola. */
function dateFormat(locale: string, options: Intl.DateTimeFormatOptions): Intl.DateTimeFormat {
  const key = `${locale}|${JSON.stringify(options)}`
  let format = formatters.get(key)
  if (!format) {
    format = new Intl.DateTimeFormat(locale, options)
    formatters.set(key, format)
  }
  return format
}

/** Giorno (AAAA-MM-GG) e ora (HH:mm) di un istante, nel fuso dell'utente. */
export function localParts(instant: string | Date): { date: string; time: string } {
  // 'en-CA' dà le cifre nell'ordine anno-mese-giorno: è un formato tecnico, non dipende dalla lingua dell'interfaccia.
  const parts = dateFormat('en-CA', {
    timeZone: timeZone(), hourCycle: 'h23', year: 'numeric', month: '2-digit', day: '2-digit', hour: '2-digit', minute: '2-digit',
  })
  const found = Object.fromEntries(parts.formatToParts(new Date(instant)).map((part) => [part.type, part.value]))
  return { date: `${found.year}-${found.month}-${found.day}`, time: `${found.hour}:${found.minute}` }
}

/** Giorno della settimana, giorno e mese di un istante nel fuso dell'utente, per esempio «giovedì 5 novembre». */
export const formatLongDay = (instant: string | Date): string =>
  dateFormat(intlLocale(), { timeZone: timeZone(), weekday: 'long', day: 'numeric', month: 'long' }).format(new Date(instant))

/** Giorno breve, con il giorno della settimana, di una data AAAA-MM-GG: per esempio «lun 30 nov». */
export const formatShortWeekday = (date: string): string =>
  dateFormat(intlLocale(), { timeZone: 'UTC', weekday: 'short', day: 'numeric', month: 'short' }).format(new Date(`${date}T00:00:00Z`))

/** Nome del mese di una data AAAA-MM-GG nella lingua attiva, per esempio «novembre». */
const monthName = (date: string): string =>
  dateFormat(intlLocale(), { timeZone: 'UTC', month: 'long' }).format(new Date(`${date}T00:00:00Z`))

/**
 * Giorni da first a last (AAAA-MM-GG, estremi compresi) in forma di titolo: «2 – 6 novembre 2026»,
 * «30 novembre – 4 dicembre 2026», «28 dicembre 2026 – 1 gennaio 2027»; in inglese «2 – 6 November 2026».
 */
export function formatDayRange(first: string, last: string): string {
  const describe = (date: string) => ({ day: Number(date.slice(8, 10)), month: monthName(date), year: date.slice(0, 4) })
  const from = describe(first)
  const to = describe(last)
  const end = `${to.day} ${to.month} ${to.year}`
  if (first === last) return end
  if (from.year !== to.year) return `${from.day} ${from.month} ${from.year} – ${end}`
  return from.month !== to.month ? `${from.day} ${from.month} – ${end}` : `${from.day} – ${end}`
}

/** Mese e anno di una data AAAA-MM-GG nella lingua attiva, per esempio «dicembre 2026»: titolo della vista del mese. */
export const formatMonthYear = (date: string): string =>
  dateFormat(intlLocale(), { timeZone: 'UTC', month: 'long', year: 'numeric' }).format(new Date(`${date}T00:00:00Z`))

/** Giorno, mese e anno di una data AAAA-MM-GG nella lingua attiva, per esempio «21 dicembre 2026»: titolo della vista del giorno. */
export const formatFullDate = (date: string): string =>
  dateFormat(intlLocale(), { timeZone: 'UTC', day: 'numeric', month: 'long', year: 'numeric' }).format(new Date(`${date}T00:00:00Z`))

/** Data di oggi (AAAA-MM-GG) nel fuso dell'utente. */
export const today = (): string => localParts(new Date()).date

/** Primo giorno del mese che sta a «months» mesi da quello della data AAAA-MM-GG; 0 dà il mese stesso. */
export function monthStart(date: string, months = 0): string {
  return new Date(Date.UTC(Number(date.slice(0, 4)), Number(date.slice(5, 7)) - 1 + months, 1)).toISOString().slice(0, 10)
}

/** Sposta di alcuni giorni una data AAAA-MM-GG. */
export function addDays(date: string, days: number): string {
  const moved = new Date(`${date}T00:00:00Z`)
  moved.setUTCDate(moved.getUTCDate() + days)
  return moved.toISOString().slice(0, 10)
}

/** Durata in ore e minuti, per esempio 7:30. */
export function formatDuration(seconds: number): string {
  const minutes = Math.round(seconds / 60)
  return `${Math.floor(minutes / 60)}:${String(minutes % 60).padStart(2, '0')}`
}

/** Data AAAA-MM-GG in cifre nella forma della lingua attiva: GG/MM/AAAA in italiano e in inglese britannico. */
export const formatDate = (date: string): string =>
  dateFormat(intlLocale(), { timeZone: 'UTC', day: '2-digit', month: '2-digit', year: 'numeric' }).format(new Date(`${date}T00:00:00Z`))

/**
 * Scorciatoie del periodo usate dalle pagine con un filtro di date: ultimi 30 giorni (oggi compreso), mese corrente e
 * scorso, trimestre scorso, anno corrente, tutto, oppure scelto a mano («custom»).
 */
export type PeriodKind = 'last30' | 'thisMonth' | 'lastMonth' | 'lastQuarter' | 'thisYear' | 'all' | 'custom'

/** Estremi di un periodo (AAAA-MM-GG, compresi) nel fuso dell'utente; null lascia aperto quel lato. «custom» usa custom. */
export function periodRange(kind: PeriodKind, custom: { from: string; to: string }, now = today()): { from: string | null; to: string | null } {
  const quarterShift = -((Number(now.slice(5, 7)) - 1) % 3)
  switch (kind) {
    case 'last30': return { from: addDays(now, -29), to: now }
    case 'thisMonth': return { from: monthStart(now), to: addDays(monthStart(now, 1), -1) }
    case 'lastMonth': return { from: monthStart(now, -1), to: addDays(monthStart(now), -1) }
    case 'lastQuarter': return { from: monthStart(now, quarterShift - 3), to: addDays(monthStart(now, quarterShift), -1) }
    case 'thisYear': return { from: `${now.slice(0, 4)}-01-01`, to: `${now.slice(0, 4)}-12-31` }
    case 'all': return { from: null, to: null }
    default: return { from: custom.from || null, to: custom.to || null }
  }
}

/** Periodo in parole, nella lingua attiva: «01/11/2026 – 30/11/2026», «dal …», «fino al …» o «tutte le date». */
export function formatPeriod({ from, to }: { from: string | null; to: string | null }): string {
  const { t } = i18n.global
  if (from && to) return t('common.period.range', { from: formatDate(from), to: formatDate(to) })
  if (from) return t('common.period.from', { from: formatDate(from) })
  if (to) return t('common.period.to', { to: formatDate(to) })
  return t('common.period.all')
}
