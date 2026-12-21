// Interfaccia dal vivo: un'unica connessione per tutta l'interfaccia a GET /api/events (Server-Sent Events, letti con
// EventSource), da cui il servizio avvisa a ogni scrittura sul database, da qualunque strada arrivi: un'altra scheda,
// l'MCP. Ogni pagina aperta si iscrive con useLiveReload e rilegge ciò che mostra. Una connessione sola, non una per
// pagina: il browser ne concede circa sei per indirizzo. Se la connessione cade, EventSource la riapre da solo, salvo
// quando il server risponde con un errore: allora la riapre startLiveUpdates. Alla riapertura le pagine rileggono
// comunque, perché nel frattempo possono essersi perse delle modifiche (per esempio durante un aggiornamento del server).
// Il ping del servizio porta il numero della sua versione: se è diverso da quello della pagina, il server è stato aggiornato
// dopo l'apertura e serverVersion lo dice, perché l'interfaccia inviti a ricaricare.
// A ogni avviso si rileggono anche le impostazioni (i18n.ts): un cambio di lingua o di Paese fatto altrove (un'altra
// scheda, l'MCP) ridisegna la pagina nella lingua nuova e fa rileggere le festività, senza ricaricare.
import { onBeforeUnmount, ref } from 'vue'
import { refreshSettings } from './i18n'

/** Versione della pagina, fissata alla compilazione; «sviluppo» fuori dall'immagine, come il servizio. */
export const appVersion = __OROCLOCCO_VERSIONE__

/** Versione annunciata dal servizio, null finché non arriva il primo ping. */
export const serverVersion = ref<string | null>(null)

/**
 * Falso quando il collegamento agli avvisi è interrotto da più di OFFLINE_AFTER_MS: la pagina mostra la banda rossa,
 * perché i dati potrebbero non essere aggiornati. Un'interruzione più breve (un riavvio veloce) non si segnala.
 */
export const serverConnected = ref(true)
const OFFLINE_AFTER_MS = 5000
let offlineTimer: number | undefined

// Più avvisi ravvicinati (una pagina che salva e poi rilegge, un'importazione) diventano una sola rilettura.
const DEBOUNCE_MS = 300

const readers = new Set<() => void>()
let started = false
let timer: number | undefined

function schedule(): void {
  window.clearTimeout(timer)
  timer = window.setTimeout(() => {
    void refreshSettings()
    for (const reload of readers) reload()
  }, DEBOUNCE_MS)
}

// Attesa prima di riaprire una connessione che il browser ha abbandonato: raddoppia a ogni tentativo fallito, fino al massimo.
const RETRY_MIN_MS = 2000
const RETRY_MAX_MS = 30000

/**
 * Apre la connessione agli avvisi del servizio; va chiamata una volta all'avvio. Senza EventSource non fa nulla.
 * Se la rete cade, EventSource riprova da solo; ma se il server risponde con un errore (un riavvio o un errore
 * temporaneo del proxy) il browser chiude per sempre: allora la connessione si riapre da qui.
 * Dopo ogni interruzione, al ritorno le pagine rileggono, perché nel frattempo i dati possono essere cambiati.
 */
export function startLiveUpdates(): void {
  if (started || typeof EventSource === 'undefined') return
  started = true
  let opened = false
  let interrupted = false
  let retryMs = RETRY_MIN_MS

  const connect = (): void => {
    const source = new EventSource('/api/events')
    source.addEventListener('open', () => {
      window.clearTimeout(offlineTimer)
      offlineTimer = undefined
      serverConnected.value = true
      if (opened || interrupted) schedule()
      opened = true
      interrupted = false
      retryMs = RETRY_MIN_MS
    })
    source.addEventListener('changed', schedule)
    source.addEventListener('ping', (event) => {
      serverVersion.value = (event as MessageEvent<string>).data
    })
    source.addEventListener('error', () => {
      interrupted = true
      offlineTimer ??= window.setTimeout(() => { serverConnected.value = false }, OFFLINE_AFTER_MS)
      if (source.readyState !== EventSource.CLOSED) return
      source.close()
      window.setTimeout(connect, retryMs)
      retryMs = Math.min(retryMs * 2, RETRY_MAX_MS)
    })
  }
  connect()
}

/**
 * Fa eseguire reload a ogni modifica dei dati segnalata dal servizio e a ogni riapertura della connessione dopo una
 * caduta; l'iscrizione finisce quando il componente si smonta. Va chiamata dentro il setup di un componente.
 */
export function useLiveReload(reload: () => void): void {
  readers.add(reload)
  onBeforeUnmount(() => readers.delete(reload))
}
