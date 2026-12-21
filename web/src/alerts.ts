// Avvisi del sistema e segno sull'icona dell'app. Il browser li concede solo in un contesto sicuro (indirizzo https, o
// la macchina stessa): sull'indirizzo http della rete di casa questo modulo non fa nulla.
// - Segno sull'icona: un pallino sull'icona dell'app installata finché c'è un timer in corso. Il timer si avvia e si
//   ferma solo dall'MCP; l'interfaccia ne mostra soltanto lo stato.
// - Avvisi: solo se attivati dal menu laterale, mai chiesti da soli, e al più uno per caso. Il timer acceso da quattro
//   ore (una volta per timer) e, nei giorni lavorativi dalle 18:30, nessuna voce registrata oggi (una volta al giorno).
//   Lavorativi vuol dire fra i giorni dell'orario di lavoro (pagina «Impostazioni») e non festivi nel Paese scelto.
// Gli avvisi passano dal service worker (sw.js) e arrivano solo mentre una pagina di Oroclocco è aperta, anche ridotta a
// icona: il servizio non manda avvisi da sé. I controlli girano all'avvio, a ogni modifica dei dati e una volta al minuto.
// I testi degli avvisi sono nella lingua dell'interfaccia (area «alerts» dei file delle lingue).
import { ref } from 'vue'
import { api, type Entry } from './api'
import { i18n } from './i18n'
import { localParts } from './time'

const ENABLED_KEY = 'oroclocco.avvisi'
// Ultimo timer e ultimo giorno già controllati: ognuno dà al più un avviso, anche con più pagine aperte.
const TIMER_KEY = 'oroclocco.avvisi.timer'
const DAY_KEY = 'oroclocco.avvisi.giorno'

/** Ore di timer acceso oltre le quali arriva l'avviso. */
export const TIMER_ALERT_HOURS = 4
/** Ora (HH:mm) dei giorni lavorativi da cui si avvisa se oggi non c'è nessuna voce. */
export const DAY_ALERT_TIME = '18:30'
const CHECK_INTERVAL_MS = 60_000

/** Vero se il browser permette gli avvisi a questa pagina: contesto sicuro, avvisi e service worker disponibili. */
export const alertsSupported = window.isSecureContext && 'Notification' in window && 'serviceWorker' in navigator

const badgeSupported = 'setAppBadge' in navigator

// localStorage può mancare o rifiutare la scrittura (finestra anonima, dati del sito bloccati): gli avvisi restano spenti.
function read(key: string): string | null {
  try { return localStorage.getItem(key) } catch { return null }
}
function write(key: string, value: string | null): void {
  try {
    if (value === null) localStorage.removeItem(key)
    else localStorage.setItem(key, value)
  } catch { /* preferenza non salvata: vale solo per questa pagina */ }
}

/** Avvisi attivi su questo dispositivo: scelti dal menu e ancora permessi dal browser. */
export const alertsEnabled = ref(alertsSupported && read(ENABLED_KEY) === '1' && Notification.permission === 'granted')

const registerWorker = () => navigator.serviceWorker.register('/sw.js')

async function notify(title: string, body: string, tag: string): Promise<void> {
  const registration = await navigator.serviceWorker.ready
  await registration.showNotification(title, { body, tag, icon: '/icone/oroclocco-192.png' })
}

function updateBadge(running: boolean): void {
  if (!badgeSupported) return
  // Il browser può rifiutare il segno (app non installata): non è un errore da mostrare.
  const request = running ? navigator.setAppBadge() : navigator.clearAppBadge()
  request.catch(() => undefined)
}

async function checkTimer(entry: Entry): Promise<void> {
  if (Date.now() - Date.parse(entry.start) < TIMER_ALERT_HOURS * 3_600_000) return
  if (read(TIMER_KEY) === String(entry.id)) return
  write(TIMER_KEY, String(entry.id))
  const { t } = i18n.global
  const what = [entry.description || t('alerts.noDescription'), entry.projectName].filter(Boolean).join(' · ')
  await notify(t('alerts.timerTitle', { hours: TIMER_ALERT_HOURS }), t('alerts.timerBody', { what }), 'oroclocco-timer')
}

async function checkDay(): Promise<void> {
  const now = localParts(new Date())
  if (now.time < DAY_ALERT_TIME || read(DAY_KEY) === now.date) return
  // Giorno della settimana come nell'orario di lavoro: 1 lunedì … 7 domenica (getUTCDay dà 0 per la domenica).
  const weekday = new Date(`${now.date}T12:00:00Z`).getUTCDay() || 7
  const [schedule, holidays, entries] = await Promise.all([
    api.workSchedule(), api.holidays(now.date, now.date), api.entries(now.date, now.date),
  ])
  write(DAY_KEY, now.date)
  if (!schedule.days.includes(weekday) || holidays.length > 0 || entries.length > 0) return
  const { t } = i18n.global
  await notify(t('alerts.dayTitle'), t('alerts.dayBody'), 'oroclocco-giorno')
}

let checking = false
/** Legge il timer, aggiorna il segno sull'icona e, se gli avvisi sono attivi, controlla i due casi. */
export async function checkAlerts(): Promise<void> {
  if ((!badgeSupported && !alertsSupported) || checking) return
  checking = true
  try {
    const timer = await api.timer()
    updateBadge(timer.running)
    if (!alertsEnabled.value) return
    if (timer.entry) await checkTimer(timer.entry)
    await checkDay()
  } catch (failure) {
    // Controllo di sottofondo: il prossimo, fra un minuto, riprova; gli errori del servizio li mostrano le pagine.
    // Messaggio per lo sviluppatore nella console, non per l'utente: resta in italiano come i commenti.
    console.warn('Controllo degli avvisi non riuscito', failure)
  } finally {
    checking = false
  }
}

/** Avvia i controlli periodici; va chiamata una volta all'avvio dell'interfaccia. */
export function startAlerts(): void {
  if (!badgeSupported && !alertsSupported) return
  if (alertsEnabled.value) registerWorker().catch((failure) => console.warn('Service worker non registrato', failure))
  void checkAlerts()
  window.setInterval(() => void checkAlerts(), CHECK_INTERVAL_MS)
}

/**
 * Attiva o spegne gli avvisi su questo dispositivo. Attivandoli il browser chiede il permesso, solo qui, dopo un clic:
 * restituisce 'denied' se il permesso manca (negato prima o adesso), altrimenti lo stato nuovo.
 */
export async function setAlertsEnabled(enabled: boolean): Promise<'on' | 'off' | 'denied'> {
  if (!enabled) {
    write(ENABLED_KEY, null)
    alertsEnabled.value = false
    return 'off'
  }
  if (!alertsSupported) return 'denied'
  const permission = Notification.permission === 'granted' ? 'granted' : await Notification.requestPermission()
  if (permission !== 'granted') return 'denied'
  write(ENABLED_KEY, '1')
  alertsEnabled.value = true
  await registerWorker()
  void checkAlerts()
  return 'on'
}
