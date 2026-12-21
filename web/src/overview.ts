// Pagina «Progetti» (ProjectsOverviewView.vue e le sue tre viste): etichette delle undici fasi, età dell'ultima attività,
// gradi di attenuazione dei progetti fermi, ore mostrate per progetto e vista ricordata nel browser. Qui non si calcolano
// ore né totali: li dà il servizio con la panoramica (GET /api/project-overview), come i colori di clienti e progetti.// Le parole (fasi, filtri, età, fonti delle ore) stanno nei file delle lingue, area «overview»: le etichette esportate qui
// sono proprietà calcolate che leggono la lingua attiva a ogni lettura, così chi le mostra segue un cambio di lingua.
import type { BillingClass, Project, ProjectActivity, ProjectOverview, ProjectOverviewLine, ProjectPhase } from './api'
import { i18n, intlLocale } from './i18n'
import { colorOrNeutral, compareText } from './shared'
import { formatDate, formatDuration } from './time'

const t = (key: string, named: Record<string, unknown> = {}) => i18n.global.t(key, named)

/**
 * Famiglia di una fase, che ne decide il colore del segno: prima dello sviluppo, in lavorazione, rilasciato, in attesa,
 * in pausa, chiuso, da assegnare.
 */
export type PhaseFamily = 'early' | 'active' | 'done' | 'wait' | 'pause' | 'closed' | 'unset'

/**
 * Una fase con il suo codice (null = «Fase da assegnare»), l'etichetta nella lingua attiva, la famiglia
 * di colore e la fascia della vista Fasi: il percorso dall'idea al rilascio, i fermi, ciò che sta fuori dal percorso.
 */
export interface PhaseInfo { readonly code: ProjectPhase | null; readonly label: string; readonly family: PhaseFamily; readonly band: 'path' | 'still' | 'end' }

/** Una fase con l'etichetta letta dai file delle lingue (overview.phases.<codice>, NONE per la fase da assegnare). */
function phase(code: ProjectPhase | null, family: PhaseFamily, band: PhaseInfo['band']): PhaseInfo {
  return { code, family, band, get label() { return t(`overview.phases.${code ?? 'NONE'}`) } }
}

/** Le undici fasi, nell'ordine del flusso di lavoro (dall'idea al rilascio, poi i fermi e ciò che sta fuori dal percorso). */
export const PHASES: PhaseInfo[] = [
  phase('IDEA', 'early', 'path'),
  phase('ANALYSIS', 'early', 'path'),
  phase('QUOTE', 'early', 'path'),
  phase('DESIGN', 'early', 'path'),
  phase('DEVELOPMENT', 'active', 'path'),
  phase('BETA', 'active', 'path'),
  phase('RELEASED', 'done', 'path'),
  phase('EVOLUTION', 'active', 'path'),
  phase('WAITING_CLIENT', 'wait', 'still'),
  phase('PAUSED', 'pause', 'still'),
  phase('CLOSED', 'closed', 'end'),
]

/** Il progetto senza fase. */
export const NO_PHASE: PhaseInfo = phase(null, 'unset', 'end')

/** Fase di un codice; «Fase da assegnare» se manca. */
export const phaseInfo = (code: ProjectPhase | null): PhaseInfo => PHASES.find((phase) => phase.code === code) ?? NO_PHASE

/** Viste della pagina, sugli stessi dati: mappa delle settimane, elenco per attività, colonne per fase. */
export type OverviewView = 'weeks' | 'list' | 'phases'

const VIEW_KEY = 'oroclocco.progetti-vista'

/** Ultima vista scelta, ricordata nel browser; se la memoria locale non c'è o non è leggibile, la mappa delle settimane. */
export function readView(): OverviewView {
  try {
    const saved = localStorage.getItem(VIEW_KEY)
    return saved === 'list' || saved === 'phases' ? saved : 'weeks'
  } catch {
    return 'weeks'
  }
}

/** Ricorda nel browser la vista scelta. */
export function saveView(view: OverviewView): void {
  try {
    localStorage.setItem(VIEW_KEY, view)
  } catch {
    // Senza memoria locale la scelta vale fino alla prossima apertura della pagina, come per il menu.
  }
}

/**
 * Scelte del filtro per fatturazione; 'ALL' vale «tutti» (un valore e non null, perché la scelta a pulsanti tratta null
 * come «nessuna scelta»). Il filtro lo applica il servizio, che calcola anche i totali.
 */
export type BillingFilter = BillingClass | 'ALL'
export const BILLING_FILTERS: { readonly value: BillingFilter; readonly label: string }[] = (['ALL', 'HOURLY', 'FIXED', 'NOT_BILLABLE'] as const)
  .map((value) => ({ value, get label() { return t(`overview.billingFilter.${value}`) } }))

/** Classe di fatturazione di un progetto in parole, come nel filtro, nella lingua attiva. */
export const BILLING_LABELS: Readonly<Record<BillingClass, string>> = {
  get HOURLY() { return t('overview.billingClass.HOURLY') },
  get FIXED() { return t('overview.billingClass.FIXED') },
  get NOT_BILLABLE() { return t('overview.billingClass.NOT_BILLABLE') },
}

/** Giorni fra due date AAAA-MM-GG; positivo se to viene dopo from. */
export function daysBetween(from: string, to: string): number {
  return Math.round((Date.parse(`${to}T00:00:00Z`) - Date.parse(`${from}T00:00:00Z`)) / 86_400_000)
}

/**
 * Età in parole, nella lingua attiva: «oggi», «ieri», «N giorni fa» fino a 59 giorni, poi mesi e anni; «mai» per un
 * progetto mai lavorato. Mesi e anni hanno la forma singolare e plurale nei file delle lingue.
 */
export function ageLabel(days: number | null): string {
  if (days === null) return t('overview.age.never')
  if (days <= 0) return t('overview.age.today')
  if (days === 1) return t('overview.age.yesterday')
  if (days < 60) return t('overview.age.days', { n: days })
  if (days < 730) return i18n.global.t('overview.age.months', Math.floor(days / 30.44))
  return i18n.global.t('overview.age.years', Math.floor(days / 365.25))
}

/** Oltre questi giorni senza attività un progetto con la fase aperta è «fermo». */
export const STALE_DAYS = 30

/**
 * Grado di attenuazione di un progetto, da 0 (lavorato negli ultimi 3 giorni, colore pieno) a 4 (fermo da oltre 30
 * giorni o mai lavorato, il più tenue), per gradi: fino a 3 giorni, 7, 14, 30, oltre.
 */
export function fadeStep(days: number | null): number {
  if (days === null || days > STALE_DAYS) return 4
  if (days <= 3) return 0
  if (days <= 7) return 1
  return days <= 14 ? 2 : 3
}

/** Fonte delle ore mostrate per un progetto. */
export type HoursSource = 'machine' | 'human'

/** Nome della fonte delle ore nelle pagine, nella lingua attiva. */
export const SOURCE_LABELS: Readonly<Record<HoursSource, string>> = {
  get machine() { return t('overview.source.machine') },
  get human() { return t('overview.source.human') },
}

/** Ore decimali del servizio in ore e minuti, per esempio 1,5 → 1:30. */
export const formatHours = (hours: number): string => formatDuration(Math.round(hours * 3600))

const shortDayFormats = new Map<string, Intl.DateTimeFormat>()

/** Giorno breve di una data AAAA-MM-GG nella lingua attiva, per esempio «5 ott» in italiano, «5 Oct» in inglese. */
export function formatShortDay(date: string): string {
  const locale = intlLocale()
  let format = shortDayFormats.get(locale)
  if (!format) {
    format = new Intl.DateTimeFormat(locale, { timeZone: 'UTC', day: 'numeric', month: 'short' })
    shortDayFormats.set(locale, format)
  }
  return format.format(new Date(`${date}T00:00:00Z`))
}

/**
 * Un progetto pronto per le viste: la riga della panoramica, il titolo (denominazione completa o codice), i giorni
 * dall'ultima attività contati dal «oggi» del servizio, il grado di attenuazione, se è fermo, la fase, le ore mostrate
 * (ore macchina se nelle otto settimane ce ne sono, altrimenti ore uomo: mai sommate) con la fonte e il totale, e il
 * colore del cliente calcolato dal servizio.
 */
export interface OverviewItem {
  line: ProjectOverviewLine
  title: string
  days: number | null
  fade: number
  stale: boolean
  phase: PhaseInfo
  source: HoursSource
  hours: number[]
  total: number
  clientColor: string
}

const sum = (values: number[]) => values.reduce((total, value) => total + value, 0)

/**
 * Prepara i progetti della panoramica per le viste; projects dà il colore del cliente (clientColor) che il servizio
 * calcola per ogni progetto: un progetto che non vi compare prende il grigio neutro.
 */
export function overviewItems(overview: ProjectOverview, projects: Project[]): OverviewItem[] {
  const colors = new Map(projects.map((project) => [project.id, project]))
  return overview.projects.map((line) => {
    const days = line.lastActivity ? daysBetween(line.lastActivity.date, overview.today) : null
    const machine = sum(line.machineHours) > 0
    const hours = machine ? line.machineHours : line.humanHours
    const project = colors.get(line.id)
    return {
      line,
      title: line.fullName || line.name,
      days,
      fade: fadeStep(days),
      stale: days !== null && days > STALE_DAYS && line.phase !== 'CLOSED',
      phase: phaseInfo(line.phase),
      source: machine ? 'machine' : 'human',
      hours,
      total: sum(hours),
      clientColor: colorOrNeutral(project?.clientColor),
    }
  })
}

/** Ordine per ultima attività: dal più recente, i mai lavorati in fondo, poi per codice. */
export function byRecentActivity(a: OverviewItem, b: OverviewItem): number {
  if (a.days !== b.days) {
    if (a.days === null) return 1
    if (b.days === null) return -1
    return a.days - b.days
  }
  return compareText(a.line.name, b.line.name)
}

/** Fonte dell'ultima attività in parole, nella lingua attiva: «ore macchina» o «voci registrate». */
export const activitySource = (source: ProjectActivity['source']): string =>
  t(source === 'MACHINE' ? 'overview.activitySource.machine' : 'overview.activitySource.entries')

/** Suggerimento dell'ultima attività: data e fonte, oppure «mai lavorato». */
export function activityTitle(item: OverviewItem): string {
  const activity = item.line.lastActivity
  if (!activity) return t('overview.neverWorked')
  return t('overview.lastActivity', { date: formatDate(activity.date), source: activitySource(activity.source) })
}
