// Stato del menu laterale, condiviso fra la radice (App.vue, che mostra il menu una volta sola accanto alla pagina), il
// pulsante nella barra di ogni pagina (MenuButton.vue) e le pagine che aggiungono al menu le proprie impostazioni.
// Sullo schermo largo il menu aperto stringe la pagina e lo stato si ricorda nel browser; sullo schermo stretto il menu
// si apre sopra la pagina, parte sempre chiuso e non si ricorda.
import { computed, onBeforeUnmount, ref, shallowRef, type Ref } from 'vue'

/**
 * Pagine dell'applicazione, una funzione per pagina: 'overview' è la pagina «Progetti» (colpo d'occhio sull'avanzamento),
 * 'diary' il «Diario» (tutto ciò che è stato fatto su un progetto), 'projects' l'«Anagrafica progetti».
 */
export type AppPage = 'calendar' | 'overview' | 'diary' | 'export' | 'invoices' | 'machine' | 'folders' | 'projects' | 'clients' | 'settings'

/** Pagina mostrata; la cambia il menu, o una pagina che rimanda a un'altra (le ore macchina alle cartelle da abbinare). */
export const currentPage = ref<AppPage>('calendar')

/**
 * Voce del menu; checked è presente solo per le opzioni che si attivano, disabled per quelle non disponibili, current
 * segna la pagina mostrata.
 */
export interface AppMenuItem { label: string; checked?: boolean; disabled?: boolean; current?: boolean; command?: () => void; items?: AppMenuItem[] }

const OPEN_KEY = 'oroclocco.menu-aperto'
// Stessa soglia di styles.css: sotto, il menu si apre sopra la pagina invece di stringerla.
const narrowQuery = window.matchMedia('(max-width: 767px)')

/** Vero sullo schermo stretto, dove il menu si apre sopra la pagina. */
export const narrowScreen = ref(narrowQuery.matches)

// Il browser può negare l'accesso alla memoria locale (navigazione privata, dati bloccati): allora vale il predefinito.
function readWideOpen(): boolean {
  try {
    return localStorage.getItem(OPEN_KEY) !== 'false'
  } catch {
    return true
  }
}

const wideOpen = ref(readWideOpen())
const narrowOpen = ref(false)

narrowQuery.addEventListener('change', (event) => {
  narrowScreen.value = event.matches
  narrowOpen.value = false
})

/** Vero se il menu è aperto nella larghezza attuale dello schermo. */
export const menuOpen = computed(() => (narrowScreen.value ? narrowOpen.value : wideOpen.value))

/** Apre o chiude il menu; sullo schermo largo la scelta si ricorda nel browser. */
export function setMenuOpen(open: boolean): void {
  if (narrowScreen.value) {
    narrowOpen.value = open
    return
  }
  wideOpen.value = open
  try {
    localStorage.setItem(OPEN_KEY, String(open))
  } catch {
    // Senza memoria locale la scelta vale fino alla prossima apertura della pagina.
  }
}

export const toggleMenu = (): void => setMenuOpen(!menuOpen.value)

// Funzione che legge le impostazioni della pagina mostrata; null se la pagina non ne ha.
const settingsSource = shallowRef<(() => AppMenuItem[]) | null>(null)

/** Gruppi di impostazioni della pagina mostrata, nel menu sotto le pagine. */
export const pageSettings = computed<AppMenuItem[]>(() => settingsSource.value?.() ?? [])

/**
 * Mette nel menu le impostazioni della pagina che la chiama, finché resta aperta. Va chiamata dentro il setup di un
 * componente; settings è di norma un computed, così il segno di spunta segue i valori.
 */
export function usePageSettings(settings: Readonly<Ref<AppMenuItem[]>>): void {
  const source = () => settings.value
  settingsSource.value = source
  onBeforeUnmount(() => {
    if (settingsSource.value === source) settingsSource.value = null
  })
}
