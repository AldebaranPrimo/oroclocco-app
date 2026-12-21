// Lingua dell'interfaccia e impostazioni che ne dipendono. I testi stanno in locales/<lingua>/<area>.json (un file per
// area, la cui chiave principale è il nome del file) e si uniscono qui all'avvio, con vue-i18n in modalità Composition
// API. La lingua, il Paese delle festività e il fuso orario sono quelli salvati nel servizio (GET /api/settings): si
// leggono all'avvio e a ogni avviso dal vivo, e un cambio ridisegna le pagine aperte senza ricaricarle.
// Lingua nuova: una cartella in locales/ con gli stessi file e una riga in LANGUAGES (cultura di Intl e lingua di
// FullCalendar); i testi di OpenVue sono nell'area «common», alla voce «openvue».
import { computed, readonly, ref, shallowRef } from 'vue'
import { createI18n } from 'vue-i18n'
import type { PrimeVueConfiguration, PrimeVueLocaleOptions } from 'openvue/config'
import itCalendar from '@fullcalendar/vue3/locales/it'
import enGbCalendar from '@fullcalendar/vue3/locales/en-gb'
import { api, type Settings, type SettingsBody } from './api'

type CalendarLocale = typeof itCalendar

/**
 * Lingue che l'interfaccia sa mostrare: per ognuna la cultura di Intl, usata per date, numeri e ordinamenti (giorno prima
 * del mese e orologio a 24 ore in entrambe), e la lingua di FullCalendar.
 */
const LANGUAGES: Record<string, { intl: string; calendar: CalendarLocale }> = {
  it: { intl: 'it-IT', calendar: itCalendar },
  en: { intl: 'en-GB', calendar: enGbCalendar },
}

// Lingua di riserva per i testi che mancano in una traduzione, e lingua dell'avvio se il servizio non risponde: oggi
// l'interfaccia è in italiano, e così resta finché le impostazioni non dicono altro.
const FALLBACK_LANGUAGE = 'en'
const STARTUP_LANGUAGE = 'it'

/** Unisce i file delle lingue: { it: { common: {...}, menu: {...} }, en: {...} }. */
function loadMessages(): Record<string, Record<string, Record<string, unknown>>> {
  const files = import.meta.glob<Record<string, unknown>>('./locales/*/*.json', { eager: true, import: 'default' })
  const messages: Record<string, Record<string, Record<string, unknown>>> = {}
  for (const [path, content] of Object.entries(files)) {
    const match = /\/locales\/([^/]+)\/([^/]+)\.json$/.exec(path)
    if (!match) continue
    const [, language, area] = match
    ;(messages[language] ??= {})[area] = content
  }
  return messages
}

/** Istanza di vue-i18n dell'applicazione; nei moduli fuori dai componenti i testi si leggono con i18n.global.t. */
export const i18n = createI18n({
  legacy: false,
  locale: STARTUP_LANGUAGE,
  fallbackLocale: FALLBACK_LANGUAGE,
  messages: loadMessages(),
})

/** Codice della lingua attiva ('it', 'en'); reattivo, come tutto ciò che lo legge. */
export const language = computed(() => i18n.global.locale.value)

/** Cultura di Intl della lingua attiva ('it-IT', 'en-GB'); letta a ogni chiamata, così i formati seguono un cambio di lingua. */
export function intlLocale(): string {
  return (LANGUAGES[i18n.global.locale.value] ?? LANGUAGES[FALLBACK_LANGUAGE]).intl
}

/** Lingua di FullCalendar per la lingua attiva. */
export const calendarLocale = computed(() => (LANGUAGES[language.value] ?? LANGUAGES[FALLBACK_LANGUAGE]).calendar)

// Fuso orario delle pagine: quello del servizio; finché non arriva, o se non risponde, quello del browser.
const zone = ref(Intl.DateTimeFormat().resolvedOptions().timeZone)

/** Fuso orario dell'utente (per esempio 'Europe/Rome'), quello del servizio; reattivo. */
export const timeZone = (): string => zone.value

/** Ultime impostazioni lette dal servizio, con gli elenchi di lingue e Paesi; null finché non arrivano. */
export const settings = shallowRef<Settings | null>(null)

// Cresce a ogni cambio di Paese o di lingua (che cambia i nomi delle festività): chi mostra festività le rilegge.
const holidaysChanges = ref(0)

/**
 * Numero che cresce quando le festività vanno rilette perché sono cambiati il Paese o la lingua; il calendario e il grafico
 * dell'esportazione lo osservano con watch e rileggono le festività del periodo mostrato.
 */
export const holidaysVersion = readonly(holidaysChanges)

// Configurazione di OpenVue, agganciata da main.ts dopo l'installazione: i suoi testi seguono la lingua.
let openVueConfig: PrimeVueConfiguration | null = null

/**
 * Testi di OpenVue nella lingua attiva (tendine con filtro, finestre, avvisi). I segnaposto «{0}» di OpenVue passano
 * intatti attraverso vue-i18n come parametro di sé stessi.
 */
export function openVueTexts(): Partial<PrimeVueLocaleOptions> {
  const t = (key: string) => i18n.global.t(`common.openvue.${key}`, ['{0}'])
  return {
    emptyFilterMessage: t('emptyFilterMessage'),
    emptyMessage: t('emptyMessage'),
    emptySearchMessage: t('emptySearchMessage'),
    emptySelectionMessage: t('emptySelectionMessage'),
    searchMessage: t('searchMessage'),
    selectionMessage: t('selectionMessage'),
    aria: { close: t('close'), selectAll: t('selectAll'), unselectAll: t('unselectAll'), listLabel: t('listLabel') },
  }
}

/** Aggancia la configurazione di OpenVue installata, per aggiornarne i testi a ogni cambio di lingua. */
export function bindOpenVue(config: PrimeVueConfiguration): void {
  openVueConfig = config
  applyOpenVueTexts()
}

// OpenVue parte con i propri testi inglesi completi: qui si sostituiscono quelli usati dall'interfaccia.
function applyOpenVueTexts(): void {
  const current = openVueConfig?.locale
  if (!openVueConfig || !current) return
  const texts = openVueTexts()
  openVueConfig.locale = { ...current, ...texts, aria: { ...current.aria, ...texts.aria } }
}

/**
 * Cambia la lingua dell'interfaccia: testi di vue-i18n, attributo lang del documento, testi di OpenVue; formati di Intl e
 * lingua di FullCalendar la leggono da qui. Non salva nulla: la lingua salvata si cambia con PATCH /api/settings.
 */
export function setLanguage(code: string): void {
  i18n.global.locale.value = code
  document.documentElement.lang = code
  applyOpenVueTexts()
}

/** Applica le impostazioni lette o appena salvate; un cambio di lingua o di Paese fa rileggere le festività. */
export function applySettings(next: Settings): void {
  const previous = settings.value
  settings.value = next
  if (next.timeZone) zone.value = next.timeZone
  if (next.language !== i18n.global.locale.value) setLanguage(next.language)
  if (previous && (previous.language !== next.language || previous.country !== next.country)) holidaysChanges.value++
}

/**
 * Legge le impostazioni all'avvio, prima di mostrare l'interfaccia. Se il servizio non risponde l'interfaccia resta in
 * italiano con il fuso del browser, e la prossima rilettura dal vivo riprova.
 */
export async function loadSettings(): Promise<void> {
  document.documentElement.lang = i18n.global.locale.value
  try {
    applySettings(await api.settings())
  } catch (failure) {
    console.warn('Impostazioni non lette: interfaccia nella lingua di partenza', failure)
  }
}

// Le riletture possono sovrapporsi: vale solo l'ultima risposta.
let settingsRequest = 0

/** Rilegge le impostazioni dopo un avviso dal vivo; un errore si ignora, perché le pagine mostrano già i propri. */
export async function refreshSettings(): Promise<void> {
  const current = ++settingsRequest
  try {
    const loaded = await api.settings()
    if (current === settingsRequest) applySettings(loaded)
  } catch (failure) {
    console.warn('Impostazioni non rilette', failure)
  }
}

/**
 * Salva lingua e/o Paese (PATCH /api/settings; country 'none' toglie il Paese) e li applica subito: la pagina si ridisegna
 * nella lingua nuova senza ricaricare. Una rilettura partita prima non sovrascrive il risultato. Lancia l'errore del servizio.
 */
export async function saveSettings(body: SettingsBody): Promise<Settings> {
  const current = ++settingsRequest
  const saved = await api.updateSettings(body)
  if (current === settingsRequest) applySettings(saved)
  return saved
}
