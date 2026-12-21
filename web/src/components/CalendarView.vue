<!--
  Vista calendario: griglia oraria (settimana, giorno) su cui si creano, spostano, ridimensionano e aprono le voci, e griglia
  del mese, senza orari, dove si leggono i totali, si aprono le voci e le si sposta di giorno; un clic su un giorno porta alla
  sua settimana. La banda a sinistra di una voce ha il colore del cliente, il fondo quello del progetto (il suo colore
  proprio o la sfumatura del cliente, calcolata dal servizio). Una voce fatturabile ha il fondo pieno e il segno €, oppure
  l'icona del pacchetto se il suo progetto è a forfait (le ore sono un registro, l'importo è fisso), una
  non fatturabile il solo contorno tratteggiato del colore del progetto; le voci fatturate hanno un aspetto proprio e non
  si possono trascinare; le voci senza progetto restano grigie. Le voci dei progetti personali hanno la casetta prima
  della sigla, nel blocco e nella scheda. Al passaggio del mouse una scheda mostra tutti i dati della voce, con un pallino
  a due colori, cliente e progetto. Con le sole ore lavorative la griglia oraria si allunga fino a riempire la finestra.
  Il blocco di una voce mostra le sue ore al posto dell'orario, che si legge dalla posizione; la scheda le mette in testa.
  Mentre lo si sposta o lo si allunga, sopra il blocco un riquadro mostra la fascia nuova, le ore e la fascia di prima.
  Giorni e periodo hanno due totali: in evidenza le ore fatturabili a ore (i forfait no), accanto il totale di tutte.
  Ogni modifica passa dall'API, quindi dalle stesse regole dell'MCP; se il servizio rifiuta, la voce torna dov'era e
  compare il motivo.
  Quando i dati cambiano da un'altra strada (un'altra scheda, l'MCP) la pagina rilegge voci, progetti, clienti, attività
  ed etichette senza cambiare vista, data o scorrimento e senza toccare la finestra aperta; durante un trascinamento,
  un ridimensionamento o una selezione la rilettura aspetta che il gesto finisca.
  Le impostazioni della vista (solo ore lavorative, solo giorni lavorativi, lavorazioni personali, ampiezza delle righe)
  stanno nel menu laterale; ore e giorni lavorativi vengono dall'orario di lavoro della pagina «Impostazioni».
  Senza la spunta «Lavorazioni personali» le voci dei clienti personali non si disegnano e non contano né nei totali né
  nella fascia oraria; se se ne salva una dalla finestra, un avviso dice perché non si vede.
  Le festività nazionali del Paese scelto nelle impostazioni, calcolate dal servizio, hanno il nome scritto sul giorno
  (intestazione della colonna, cella del mese; più feste nello stesso giorno separate da virgola) e un fondo rosato su
  tutto il giorno; restano visibili anche con «Solo giorni lavorativi». Si rileggono anche quando cambiano Paese o lingua.
  Quando il menu si apre o si chiude la griglia cambia larghezza e FullCalendar la ridisegna da solo.
  Lingua, formati, fuso orario e lingua di FullCalendar vengono da i18n.ts; i testi dall'area «calendar» dei file delle
  lingue. La settimana comincia sempre dal lunedì, in ogni lingua, come le settimane della pagina «Progetti».
-->
<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, onMounted, ref, shallowRef, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import FullCalendar from '@fullcalendar/vue3'
import dayGridPlugin from '@fullcalendar/vue3/daygrid'
import timeGridPlugin from '@fullcalendar/vue3/timegrid'
import interactionPlugin from '@fullcalendar/vue3/interaction'
import classicThemePlugin from '@fullcalendar/vue3/themes/classic'
import '@fullcalendar/vue3/skeleton.css'
import '@fullcalendar/vue3/themes/classic/theme.css'
import '@fullcalendar/vue3/themes/classic/palette.css'
import Button from 'openvue/button'
import SelectButton from 'openvue/selectbutton'
import { useToast } from 'openvue/usetoast'
import { api, type Client, type Entry, type Project, type ProjectTask, type Tag, type WorkSchedule } from '../api'
import { calendarLocale, holidaysVersion, timeZone } from '../i18n'
import { useLiveReload } from '../live'
import { usePageSettings, type AppMenuItem } from '../menu'
import { colorOrNeutral, formatAmount, formatRate, useFailureToast } from '../shared'
import { addDays, formatDate, formatDayRange, formatDuration, formatFullDate, formatLongDay, formatMonthYear, localParts } from '../time'
import EntryDialog, { type DialogRequest } from './EntryDialog.vue'
import MenuButton from './MenuButton.vue'
import PersonalIcon from './PersonalIcon.vue'

const toast = useToast()
const reportFailure = useFailureToast()
const { t } = useI18n()

const PREFS_KEY = 'oroclocco.preferenze'
// Ampiezze delle righe in minuti: le voci si registrano a quarti d'ora, quindi righe più fini non servono.
const SLOT_MINUTES = [60, 30, 15]
const slotOptions = computed(() => SLOT_MINUTES.map((value) => ({
  label: value === 60 ? t('calendar.slotHour') : t('calendar.slotMinutes', { minutes: value }),
  value,
})))
const MONTH_VIEW = 'dayGridMonth'
type ViewName = typeof MONTH_VIEW | 'timeGridWeek' | 'timeGridDay'
interface Preferences { view: ViewName; slotMinutes: number; workingDays: boolean; workingHours: boolean; personalEntries: boolean }

/** Vista oraria adatta allo schermo: sul telefono una settimana intera non si legge. */
const hourlyView = (): ViewName => (window.innerWidth < 700 ? 'timeGridDay' : 'timeGridWeek')

function loadPreferences(): Preferences {
  const defaults: Preferences = { view: hourlyView(), slotMinutes: 30, workingDays: true, workingHours: true, personalEntries: true }
  const stored = JSON.parse(localStorage.getItem(PREFS_KEY) ?? '{}') as Partial<Preferences> & { weekends?: boolean }
  // Preferenze salvate da una versione precedente: «Sabato e domenica» acceso vuol dire tutti i giorni; le righe da 5
  // minuti non esistono più, perché le voci si registrano a quarti d'ora.
  if (stored.workingDays === undefined && stored.weekends !== undefined) stored.workingDays = !stored.weekends
  if (stored.slotMinutes !== undefined && !SLOT_MINUTES.includes(stored.slotMinutes)) stored.slotMinutes = 15
  delete stored.weekends
  return { ...defaults, ...stored }
}

const initial = loadPreferences()
const view = ref<ViewName>(initial.view)
const slotMinutes = ref(initial.slotMinutes)
const workingDays = ref(initial.workingDays)
const workingHours = ref(initial.workingHours)
const personalEntries = ref(initial.personalEntries)
watch([view, slotMinutes, workingDays, workingHours, personalEntries], () => {
  const preferences: Preferences = {
    view: view.value,
    slotMinutes: slotMinutes.value,
    workingDays: workingDays.value,
    workingHours: workingHours.value,
    personalEntries: personalEntries.value,
  }
  localStorage.setItem(PREFS_KEY, JSON.stringify(preferences))
})

const viewOptions = computed(() => [
  { label: t('calendar.viewMonth'), value: MONTH_VIEW },
  { label: t('calendar.viewWeek'), value: 'timeGridWeek' },
  { label: t('calendar.viewDay'), value: 'timeGridDay' },
])

const calendar = ref<InstanceType<typeof FullCalendar>>()
const toolbar = ref<HTMLElement>()
const grid = ref<HTMLElement>()
// Le sole voci mostrate: senza «Lavorazioni personali» mancano quelle dei clienti personali.
const entries = shallowRef<Entry[]>([])
// Anche i progetti e i clienti archiviati: le voci vecchie devono mostrare colore, tariffa e denominazione.
const allProjects = ref<Project[]>([])
const clients = ref<Client[]>([])
const tasks = ref<ProjectTask[]>([])
const tags = ref<Tag[]>([])
const dialog = ref<DialogRequest | null>(null)

/*
  Periodo mostrato (vista, primo e ultimo giorno mostrati, AAAA-MM-GG), aggiornato da FullCalendar a ogni cambio. Il
  titolo si calcola da qui nella lingua attiva, così segue un cambio di lingua senza aspettare un cambio di periodo.
*/
const shownPeriod = shallowRef<{ type: string; first: string; last: string } | null>(null)
const title = computed(() => {
  const period = shownPeriod.value
  if (!period) return ''
  // Il titolo della settimana elenca i soli giorni mostrati, senza quelli nascosti.
  if (period.type === 'timeGridWeek') return formatDayRange(period.first, period.last)
  return period.type === MONTH_VIEW ? formatMonthYear(period.first) : formatFullDate(period.first)
})

const projects = computed(() => allProjects.value.filter((project) => !project.archived))
const projectById = computed(() => new Map(allProjects.value.map((project) => [project.id, project])))
const clientById = computed(() => new Map(clients.value.map((client) => [client.id, client])))
/*
  Totali del giorno e del periodo: in evidenza le ore fatturabili a ore, accanto il totale di tutte. Le voci dei progetti a
  forfait sono fatturabili ma non a ore, quindi restano fuori dal primo conteggio; le voci già fatturate ci restano.
*/
const isHourlyBillable = (entry: Entry): boolean => entry.hourlyBillable
const sumByDay = (pick: (entry: Entry) => boolean) => {
  const totals = new Map<string, number>()
  for (const entry of entries.value) {
    if (!pick(entry)) continue
    const day = entry.start.slice(0, 10)
    totals.set(day, (totals.get(day) ?? 0) + entry.durationSeconds)
  }
  return totals
}
const totalsByDay = computed(() => sumByDay(() => true))
const billableByDay = computed(() => sumByDay(isHourlyBillable))
const periodTotal = computed(() => formatDuration(entries.value.reduce((sum, entry) => sum + entry.durationSeconds, 0)))
const periodBillable = computed(() =>
  formatDuration(entries.value.filter(isHourlyBillable).reduce((sum, entry) => sum + entry.durationSeconds, 0)))
const dayTitle = (day: string) => t('calendar.dayTotals', {
  billable: formatDuration(billableByDay.value.get(day) ?? 0),
  total: formatDuration(totalsByDay.value.get(day) ?? 0),
})

/*
  Orario di lavoro, dalla pagina «Impostazioni»: decide la fascia della vista «solo ore lavorative» (allargata alle ore
  intere) e le ore che il calendario scurisce, cioè fuori orario, pausa e giorni non lavorativi. Finché non arriva vale
  l'orario di partenza del servizio.
*/
const schedule = ref<WorkSchedule>({ start: '07:00', end: '19:00', breakStart: null, breakEnd: null, days: [1, 2, 3, 4, 5] })
const toHours = (time: string) => Number(time.slice(0, 2)) + Number(time.slice(3, 5)) / 60
const workStartHour = computed(() => Math.floor(toHours(schedule.value.start)))
const workEndHour = computed(() => Math.ceil(toHours(schedule.value.end)))
/** Orario breve per il menu: «7» per le 07:00, «7:30» per le 07:30. */
const shortTime = (time: string) => `${Number(time.slice(0, 2))}${time.endsWith(':00') ? '' : time.slice(2)}`
// FullCalendar numera i giorni da 0 (domenica) a 6; l'orario li numera da 1 (lunedì) a 7 (domenica).
const businessHours = computed(() => {
  const { start, end, breakStart, breakEnd, days } = schedule.value
  const daysOfWeek = days.map((day) => day % 7)
  return breakStart && breakEnd
    ? [{ daysOfWeek, startTime: start, endTime: breakStart }, { daysOfWeek, startTime: breakEnd, endTime: end }]
    : [{ daysOfWeek, startTime: start, endTime: end }]
})
const MIN_SLOT_HEIGHT = 24

/*
  Festività del periodo mostrato, dal servizio, nel Paese e nella lingua delle impostazioni: data 'AAAA-MM-GG' → nome; più
  feste nello stesso giorno hanno i nomi uniti da virgola. Si rileggono a ogni cambio di periodo e quando cambiano Paese o
  lingua (holidaysVersion), non con le voci, perché non cambiano; vale solo l'ultima risposta. Un elenco uguale al
  precedente (di norma: nessuna festività) non si sostituisce, perché ogni sostituzione ridisegna il calendario e
  interromperebbe un trascinamento.
*/
const holidays = shallowRef(new Map<string, string>())
let holidayRequest = 0
async function loadHolidays(from: string, to: string): Promise<void> {
  const current = ++holidayRequest
  try {
    const loaded = await api.holidays(from, to)
    if (current !== holidayRequest) return
    const next = new Map<string, string>()
    for (const holiday of loaded) next.set(holiday.date, next.has(holiday.date) ? `${next.get(holiday.date)}, ${holiday.name}` : holiday.name)
    const same = next.size === holidays.value.size && [...next].every(([date, name]) => holidays.value.get(date) === name)
    if (!same) holidays.value = next
  } catch (failure) {
    if (current === holidayRequest) reportFailure(failure)
  }
}
watch(holidaysVersion, () => {
  const period = shownPeriod.value
  if (period) void loadHolidays(period.first, period.last)
})

/**
 * Fascia oraria mostrata. Con le sole ore lavorative si allarga quanto basta per le voci che ne escono: altrimenti
 * resterebbero invisibili, pur contando nei totali.
 */
const visibleHours = computed(() => {
  if (!workingHours.value) return { start: 0, end: 24 }
  let start = workStartHour.value
  let end = workEndHour.value
  for (const entry of entries.value) {
    const last = entry.end ?? entry.start
    start = Math.min(start, Number(entry.start.slice(11, 13)))
    end = Math.max(end, last.slice(0, 10) !== entry.start.slice(0, 10) ? 24 : Math.ceil(Number(last.slice(11, 13)) + Number(last.slice(14, 16)) / 60))
  }
  return { start, end }
})

const clockHour = (hour: number) => `${String(hour).padStart(2, '0')}:00:00`

const toggle = (option: { value: boolean }) => () => { option.value = !option.value }

const menuSettings = computed<AppMenuItem[]>(() => [
  {
    label: t('calendar.menuView'),
    items: [
      {
        label: t('calendar.menuWorkingHours', { start: shortTime(schedule.value.start), end: shortTime(schedule.value.end) }),
        checked: workingHours.value,
        command: toggle(workingHours),
      },
      { label: t('calendar.menuWorkingDays'), checked: workingDays.value, command: toggle(workingDays) },
      { label: t('calendar.menuPersonal'), checked: personalEntries.value, command: toggle(personalEntries) },
    ],
  },
  {
    label: t('calendar.menuSlots'),
    items: slotOptions.value.map((option) => ({
      label: option.label,
      checked: slotMinutes.value === option.value,
      command: () => { slotMinutes.value = option.value },
    })),
  },
])
usePageSettings(menuSettings)

/**
 * Colori della voce, '#RRGGBB' in maiuscolo: client per la banda a sinistra, project per il fondo e il contorno. Senza
 * progetto, o finché i progetti non sono letti, entrambi grigi. Le riletture dei progetti ridipingono le voci da sole.
 */
function entryColors(entry: Entry): { client: string; project: string } {
  const project = entry.projectId === null ? undefined : projectById.value.get(entry.projectId)
  return { client: colorOrNeutral(project?.clientColor), project: colorOrNeutral(project?.effectiveColor) }
}

/** Sigla del progetto e del cliente, «SIGLA · CLIENTE»; il cliente manca se il progetto non ne ha. */
const entryHeading = (entry: Entry): string =>
  (entry.projectName ? [entry.projectName, entry.clientName].filter(Boolean).join(' · ') : t('calendar.noProject'))

/** Vero se la voce è fatturabile e il suo progetto è a forfait: le ore non fanno importo, servono come registro. */
const isFixed = (entry: Entry): boolean =>
  entry.billable && entry.projectId !== null && projectById.value.get(entry.projectId)?.billingType === 'FIXED'

/** Etichetta breve per chi legge la pagina con un lettore di schermo, al posto della scheda al passaggio del mouse. */
const entryLabel = (entry: Entry, timeText: string): string =>
  [
    entryHeading(entry),
    entry.clientPersonal ? t('calendar.labelPersonal') : '',
    timeText,
    t('calendar.labelHours', { hours: formatDuration(entry.durationSeconds) }),
    t(entry.invoicedOn ? 'calendar.labelInvoiced' : isFixed(entry) ? 'calendar.labelFixed' : entry.billable ? 'calendar.labelBillable' : 'calendar.labelNotBillable'),
    entry.description,
  ]
    .filter(Boolean).join(', ')

// Una voce fatturata resta com'era: oro rigato con lucchetto, qualunque sia il segno di fatturabile.
const entryClasses = (entry: Entry) => ({
  'entry-invoiced': entry.invoicedOn !== null,
  'entry-billable': entry.invoicedOn === null && entry.billable,
  'entry-unbillable': entry.invoicedOn === null && !entry.billable,
  'entry-running': entry.running,
})

/** Falso per le voci dei clienti personali quando le lavorazioni personali sono nascoste, fatturabili o no. */
const isShown = (entry: Entry): boolean => personalEntries.value || !entry.clientPersonal

async function loadEvents(info: { startStr: string; endStr: string }) {
  try {
    const from = info.startStr.slice(0, 10)
    const to = addDays(info.endStr.slice(0, 10), -1)
    const all = await api.entries(from, to)
    // La spunta si guarda a lettura finita: se cambia nel frattempo, vale l'ultima scelta.
    const loaded = all.filter(isShown)
    entries.value = loaded
    syncCard(loaded)
    const now = new Date().toISOString()
    return loaded.map((entry) => ({
      id: String(entry.id),
      start: entry.start,
      end: entry.end ?? now,
      editable: !entry.running && entry.invoicedOn === null,
      color: 'transparent',
      extendedProps: { entry },
    }))
  } catch (failure) {
    reportFailure(failure)
    return []
  }
}

const refresh = () => calendar.value?.getApi().refetchEvents()
watch(personalEntries, refresh)

/** Dopo un salvataggio dalla finestra: entry è la voce salvata, null se è stata cancellata o sbloccata. */
function onSaved(entry: Entry | null): void {
  dialog.value = null
  refresh()
  if (entry && !isShown(entry)) {
    toast.add({ severity: 'info', summary: t('calendar.savedHiddenTitle'), detail: t('calendar.savedHiddenDetail'), life: 5000 })
  }
}

function openNew(startInstant: string | Date, endInstant: string | Date): void {
  const start = localParts(startInstant)
  const end = localParts(endInstant)
  dialog.value = { kind: 'new', date: start.date, start: start.time, end: end.time }
}

function onDateClick(info: { dateStr: string }): void {
  // Nel mese il clic indica un giorno senza orario: la voce si crea dalla griglia oraria.
  if (view.value === MONTH_VIEW) {
    calendar.value?.getApi().gotoDate(info.dateStr)
    view.value = hourlyView()
    return
  }
  const start = new Date(info.dateStr)
  openNew(start, new Date(start.getTime() + 3_600_000))
}

function onSelect(info: { startStr: string; endStr: string }): void {
  calendar.value?.getApi().unselect()
  openNew(info.startStr, info.endStr)
}

function onEventClick(info: { event: { extendedProps: Record<string, unknown> } }): void {
  dialog.value = { kind: 'edit', entry: info.event.extendedProps.entry as Entry }
}

async function onEventChange(info: { event: { id: string; startStr: string; endStr: string }; revert: () => void }): Promise<void> {
  saving++
  try {
    await api.updateEntry(Number(info.event.id), {
      start: new Date(info.event.startStr).toISOString(),
      end: new Date(info.event.endStr).toISOString(),
    })
    refresh()
  } catch (failure) {
    info.revert()
    reportFailure(failure)
  } finally {
    saving--
    reloadIfWaiting()
  }
}

/*
  Interfaccia dal vivo. Una rilettura chiesta mentre si tiene premuto il mouse sulla griglia (trascinamento,
  ridimensionamento, selezione) o mentre si salva lo spostamento appena fatto aspetta la fine: altrimenti la voce
  tornerebbe per un attimo dov'era, o la selezione si interromperebbe.
*/
let pressed = false
let saving = 0
let reloadWaiting = false

// Anche qui le riletture possono sovrapporsi: vale solo l'ultima risposta.
let catalogRequest = 0
async function loadCatalog(): Promise<void> {
  const current = ++catalogRequest
  try {
    const loaded = await Promise.all([api.projects(true), api.clients(true), api.tasks(), api.tags(), api.workSchedule()])
    if (current === catalogRequest) [allProjects.value, clients.value, tasks.value, tags.value, schedule.value] = loaded
  } catch (failure) {
    if (current === catalogRequest) reportFailure(failure)
  }
}

function liveReload(): void {
  if (pressed || interacting || saving > 0) {
    reloadWaiting = true
    return
  }
  reloadWaiting = false
  refresh()
  void loadCatalog()
}

const reloadIfWaiting = () => { if (reloadWaiting) liveReload() }
const onGridPointerDown = () => { pressed = true }
function onPointerRelease(): void {
  pressed = false
  reloadIfWaiting()
}

useLiveReload(liveReload)

/*
  Scheda al passaggio del mouse. Compare dopo una breve attesa, mai durante un trascinamento o una selezione, e sparisce
  quando il mouse esce, al clic e allo scorrimento. Prima si disegna invisibile per misurarla, poi la si colloca.
*/
const HOVER_DELAY_MS = 450
const CARD_GAP = 8
const hoverCard = shallowRef<{ entry: Entry; left: number; top: number; placed: boolean } | null>(null)
const cardElement = ref<HTMLElement>()
let hoverTimer: number | undefined
let interacting = false

function onEntryEnter(event: PointerEvent, entry: Entry): void {
  if (event.pointerType !== 'mouse' || event.buttons !== 0 || interacting) return
  window.clearTimeout(hoverTimer)
  // Dopo una rilettura la voce sotto il mouse è un elemento nuovo: se la scheda è già la sua, resta dov'è.
  if (hoverCard.value?.placed && hoverCard.value.entry.id === entry.id) {
    hoverCard.value = { ...hoverCard.value, entry }
    return
  }
  const anchor = event.currentTarget as HTMLElement
  hoverTimer = window.setTimeout(() => void showCard(entry, anchor), HOVER_DELAY_MS)
}

async function showCard(entry: Entry, anchor: HTMLElement): Promise<void> {
  hoverCard.value = { entry, left: 0, top: 0, placed: false }
  await nextTick()
  if (hoverCard.value?.entry !== entry) return
  if (!cardElement.value || !anchor.isConnected) {
    hideCard()
    return
  }
  hoverCard.value = { entry, ...placeCard(anchor.getBoundingClientRect(), cardElement.value.getBoundingClientRect()), placed: true }
}

function hideCard(): void {
  window.clearTimeout(hoverTimer)
  hoverCard.value = null
}

/** Dopo una rilettura la scheda aperta mostra i dati nuovi della sua voce, e si chiude se la voce non c'è più. */
function syncCard(loaded: Entry[]): void {
  const shown = hoverCard.value
  if (!shown) return
  const fresh = loaded.find((entry) => entry.id === shown.entry.id)
  if (fresh) hoverCard.value = { ...shown, entry: fresh }
  else hideCard()
}

/** Posizione della scheda: a destra della voce, altrimenti a sinistra, altrimenti sotto o sopra; sempre dentro la finestra. */
function placeCard(anchor: DOMRect, card: DOMRect): { left: number; top: number } {
  const width = document.documentElement.clientWidth
  const height = document.documentElement.clientHeight
  const inside = (value: number, size: number, limit: number) => Math.max(CARD_GAP, Math.min(value, limit - size - CARD_GAP))
  if (anchor.right + CARD_GAP + card.width <= width - CARD_GAP) {
    return { left: anchor.right + CARD_GAP, top: inside(anchor.top, card.height, height) }
  }
  if (anchor.left - CARD_GAP - card.width >= CARD_GAP) {
    return { left: anchor.left - CARD_GAP - card.width, top: inside(anchor.top, card.height, height) }
  }
  const below = anchor.bottom + CARD_GAP
  const top = below + card.height <= height - CARD_GAP ? below : anchor.top - CARD_GAP - card.height
  return { left: inside(anchor.left, card.width, width), top: inside(top, card.height, height) }
}

const startInteraction = () => { interacting = true; hideCard() }
function endInteraction(): void {
  interacting = false
  // FullCalendar chiama eventChange subito dopo la fine del gesto, nello stesso giro: la rilettura in attesa parte dopo,
  // quando il salvataggio dello spostamento è già cominciato e quindi la fa aspettare ancora.
  queueMicrotask(reloadIfWaiting)
}

/*
  Fascia oraria durante un trascinamento o un allungamento. startStr ed endStr della copia in movimento sono orari ISO nel
  fuso del calendario, quindi ore e minuti si leggono dalle loro cifre; la fascia salvata viene dalla voce.
*/
type MovingEvent = { startStr: string; endStr: string }
const movingRange = (event: MovingEvent) => `${event.startStr.slice(11, 16)}–${event.endStr.slice(11, 16)}`
const movingHours = (event: MovingEvent) => formatDuration((Date.parse(event.endStr) - Date.parse(event.startStr)) / 1000)
const savedRange = (entry: Entry) => `${entry.start.slice(11, 16)}–${entry.end?.slice(11, 16) ?? ''}`

/** Contenuto della scheda della voce sotto il mouse: ogni riga c'è solo se ha un valore. */
const card = computed(() => {
  const entry = hoverCard.value?.entry
  if (!entry) return null
  const project = entry.projectId === null ? undefined : projectById.value.get(entry.projectId)
  const client = project?.clientId == null ? undefined : clientById.value.get(project.clientId)
  const clientName = client?.fullName || client?.name || entry.clientName
  const fixed = entry.billable && project?.billingType === 'FIXED'
  const rate = entry.billable && !fixed ? project?.effectiveHourlyRateCents ?? null : null
  return {
    colors: entryColors(entry),
    hasProject: project !== undefined,
    personal: entry.clientPersonal,
    title: project?.fullName || entry.projectName || t('calendar.noProject'),
    // Con la denominazione completa nel titolo, la sigla passa accanto al cliente; senza, è già il titolo.
    subtitle: [project?.fullName ? entry.projectName : null, clientName ? t('calendar.cardClient', { client: clientName }) : null].filter(Boolean).join(' · '),
    when: `${formatLongDay(entry.start)}, ${entry.start.slice(11, 16)}–${entry.end ? entry.end.slice(11, 16) : t('calendar.running')}`,
    duration: formatDuration(entry.durationSeconds),
    billable: entry.billable,
    fixed,
    rate: rate === null ? '' : formatRate(rate),
    amount: rate === null ? '' : formatAmount((entry.durationSeconds / 3600) * (rate / 100)),
    state: entry.invoicedOn
      ? (entry.invoiceReference
        ? t('calendar.cardInvoicedWithReference', { date: formatDate(entry.invoicedOn), reference: entry.invoiceReference })
        : t('calendar.cardInvoiced', { date: formatDate(entry.invoicedOn) }))
      : entry.billable ? t('calendar.cardToInvoice') : '',
    task: entry.taskName ?? '',
    tags: entry.tags.map((tag) => tag.name).join(', '),
    contact: project?.contactPerson ?? '',
    description: entry.description,
    note: entry.internalNote,
  }
})

/*
  Altezza delle righe della griglia oraria. Con le sole ore lavorative le righe si allungano finché la griglia riempie la
  finestra, mai sotto l'altezza minima; con tutte le 24 ore restano basse e la pagina scorre.
*/
const slotHeight = ref(MIN_SLOT_HEIGHT)
const fillsWindow = computed(() => workingHours.value && view.value !== MONTH_VIEW)

/**
 * Ricalcola l'altezza delle righe dalla griglia disegnata: ciò che non è riga (intestazione, bordi, margini) si misura,
 * così come la differenza fra l'altezza chiesta al calendario e quella effettiva di ogni riga.
 */
function fitSlotHeight(): void {
  if (!fillsWindow.value || !grid.value) return
  const slots = grid.value.querySelectorAll<HTMLElement>('[data-time]')
  if (!slots.length) return
  const count = new Set([...slots].map((slot) => slot.dataset.time)).size
  const span = slots[slots.length - 1].getBoundingClientRect().bottom - slots[0].getBoundingClientRect().top
  const surplus = span / count - slotHeight.value
  const above = grid.value.getBoundingClientRect().top + window.scrollY
  const free = document.documentElement.clientHeight - above - (grid.value.offsetHeight - span)
  slotHeight.value = Math.max(MIN_SLOT_HEIGHT, Math.floor(free / count - surplus))
}

// Classe dei giorni festivi: una funzione nuova a ogni arrivo delle festività, così FullCalendar ridisegna i giorni.
const holidayClass = computed(() => {
  const names = holidays.value
  return (info: { date: Date }) => (names.has(dayKey(info.date)) ? 'holiday' : '')
})

const options = computed(() => ({
  plugins: [classicThemePlugin, dayGridPlugin, timeGridPlugin, interactionPlugin],
  initialView: initial.view,
  initialDate: new URLSearchParams(location.search).get('date') ?? undefined,
  headerToolbar: false as const,
  height: 'auto',
  allDaySlot: false,
  locale: calendarLocale.value,
  // Lunedì in ogni lingua: senza, in inglese la settimana partirebbe dalla domenica.
  firstDay: 1,
  timeZone: timeZone(),
  nowIndicator: true,
  // Con «Solo giorni lavorativi» si nascondono i giorni che l'orario non conta (FullCalendar: 0 domenica … 6 sabato).
  hiddenDays: workingDays.value ? [0, 1, 2, 3, 4, 5, 6].filter((day) => !schedule.value.days.some((iso) => iso % 7 === day)) : [],
  slotMinTime: clockHour(visibleHours.value.start),
  slotMaxTime: clockHour(visibleHours.value.end),
  slotDuration: slotMinutes.value === 60 ? '01:00:00' : `00:${String(slotMinutes.value).padStart(2, '0')}:00`,
  snapDuration: '00:15:00',
  slotMinHeight: fillsWindow.value ? slotHeight.value : MIN_SLOT_HEIGHT,
  // Il tema lascia vuota una striscia a destra di ogni giorno: qui le voci usano tutta la larghezza della colonna.
  dayLaneInnerClass: 'lane-events',
  // Giorno festivo: classe sull'intestazione, sulla colonna della griglia oraria e sulla cella del mese.
  dayHeaderClass: holidayClass.value,
  dayLaneClass: holidayClass.value,
  dayCellClass: holidayClass.value,
  // Contenitore del numero del giorno nel mese: senza questa classe si allarga sul nome della festività ed esce dalla cella.
  dayCellTopInnerClass: 'month-top',
  selectable: true,
  selectMirror: true,
  selectMinDistance: 4,
  editable: true,
  eventResizableFromStart: true,
  businessHours: businessHours.value,
  nonBusinessHoursClass: 'non-working',
  slotEventOverlap: false,
  views: {
    // Senza i giorni dei mesi vicini, il totale in alto è quello del solo mese mostrato.
    [MONTH_VIEW]: {
      selectable: false,
      showNonCurrentDates: false,
      fixedWeekCount: false,
      eventDisplay: 'block',
      dayMaxEvents: 4,
      eventTimeFormat: { hour: '2-digit' as const, minute: '2-digit' as const, hour12: false },
    },
  },
  events: loadEvents,
  dateClick: onDateClick,
  select: onSelect,
  eventClick: onEventClick,
  eventChange: onEventChange,
  eventDragStart: startInteraction,
  eventDragStop: endInteraction,
  eventResizeStart: startInteraction,
  eventResizeStop: endInteraction,
  datesSet: (info: { view: { type: string; activeStart: Date; activeEnd: Date } }) => {
    hideCard()
    // activeEnd è escluso e non comprende i giorni nascosti: l'ultimo giorno mostrato è quello prima.
    const period = { type: info.view.type, first: dayKey(info.view.activeStart), last: addDays(dayKey(info.view.activeEnd), -1) }
    shownPeriod.value = period
    void loadHolidays(period.first, period.last)
  },
}))

watch(view, (name) => calendar.value?.getApi().changeView(name))
const move = (direction: 'prev' | 'next' | 'today') => calendar.value?.getApi()[direction]()

const dayKey = (date: Date) => localParts(date).date

/**
 * Alla prima apertura porta in vista le 8. Il calendario raggiunge l'altezza definitiva a più riprese: si aspetta che la
 * pagina sia abbastanza alta da poter scorrere fin lì, altrimenti il browser si fermerebbe prima.
 */
let positioned = false
function positionOnWorkday(): void {
  if (workingHours.value) return
  const slot = document.querySelector('[data-time="08:00:00"]')
  const head = document.querySelector('[role="rowgroup"]:has([role="columnheader"])')
  if (positioned || !slot || !head) return
  const target = slot.getBoundingClientRect().top + window.scrollY - stickyToolbarHeight() - head.getBoundingClientRect().height
  if (document.documentElement.scrollHeight - window.innerHeight < target) return
  positioned = true
  window.scrollTo(0, target)
}

/** Altezza occupata dalla barra quando resta incollata in alto; sul telefono scorre via con la pagina. */
function stickyToolbarHeight(): number {
  return toolbar.value && getComputedStyle(toolbar.value).position === 'sticky' ? toolbar.value.offsetHeight : 0
}

let layoutObserver: ResizeObserver | undefined

function onWindowResize(): void {
  hideCard()
  fitSlotHeight()
}

onMounted(async () => {
  // L'intestazione dei giorni resta incollata sotto la barra, la cui altezza cambia quando va a capo.
  layoutObserver = new ResizeObserver(() => {
    document.documentElement.style.setProperty('--toolbar-height', `${stickyToolbarHeight()}px`)
    positionOnWorkday()
    fitSlotHeight()
  })
  if (toolbar.value) layoutObserver.observe(toolbar.value)
  if (grid.value) layoutObserver.observe(grid.value)
  window.addEventListener('resize', onWindowResize)
  window.addEventListener('pointerdown', hideCard, true)
  window.addEventListener('scroll', hideCard, true)
  grid.value?.addEventListener('pointerdown', onGridPointerDown, true)
  window.addEventListener('pointerup', onPointerRelease, true)
  window.addEventListener('pointercancel', onPointerRelease, true)
  await loadCatalog()
})

onBeforeUnmount(() => {
  layoutObserver?.disconnect()
  window.removeEventListener('resize', onWindowResize)
  window.removeEventListener('pointerdown', hideCard, true)
  window.removeEventListener('scroll', hideCard, true)
  grid.value?.removeEventListener('pointerdown', onGridPointerDown, true)
  window.removeEventListener('pointerup', onPointerRelease, true)
  window.removeEventListener('pointercancel', onPointerRelease, true)
  window.clearTimeout(hoverTimer)
})
</script>

<template>
  <header ref="toolbar" class="toolbar">
    <MenuButton />
    <div class="toolbar-nav">
      <Button icon="pi pi-chevron-left" text rounded :aria-label="t('calendar.previous')" @click="move('prev')">‹</Button>
      <Button :label="t('calendar.today')" outlined size="small" @click="move('today')" />
      <Button icon="pi pi-chevron-right" text rounded :aria-label="t('calendar.next')" @click="move('next')">›</Button>
      <h1 class="toolbar-title">{{ title }}</h1>
    </div>
    <div class="toolbar-tools">
      <p class="toolbar-total" :title="t('calendar.periodTotalsHint')">
        {{ t('calendar.billable') }} <strong data-billable-total>{{ periodBillable }}</strong>
        <span class="toolbar-all">{{ t('calendar.total') }} <span data-total>{{ periodTotal }}</span></span>
      </p>
      <SelectButton v-model="view" :options="viewOptions" option-label="label" option-value="value" :allow-empty="false" size="small" :aria-label="t('calendar.view')" />
    </div>
  </header>

  <main ref="grid" class="calendar" :class="{ 'calendar-month': view === MONTH_VIEW }">
    <FullCalendar ref="calendar" :options="options">
      <template #dayHeaderContent="arg">
        <div class="day-head">
          <span>{{ arg.text }}</span>
          <!-- Nel mese ogni colonna è un giorno della settimana, non una data: il totale sta nella cella. -->
          <span v-if="view !== MONTH_VIEW" class="day-totals" :title="dayTitle(dayKey(arg.date))">
            <strong class="day-total" :data-day-billable="dayKey(arg.date)">{{ formatDuration(billableByDay.get(dayKey(arg.date)) ?? 0) }}</strong>
            <span class="day-all" :data-day-total="dayKey(arg.date)">{{ formatDuration(totalsByDay.get(dayKey(arg.date)) ?? 0) }}</span>
          </span>
          <span v-if="view !== MONTH_VIEW && holidays.has(dayKey(arg.date))" class="holiday-name" :data-holiday="dayKey(arg.date)" :title="t('calendar.holiday')">{{ holidays.get(dayKey(arg.date)) }}</span>
        </div>
      </template>
      <template #dayCellTopContent="arg">
        <span class="month-day">
          <span v-if="holidays.has(dayKey(arg.date))" class="holiday-name" :data-holiday="dayKey(arg.date)" :title="t('calendar.holiday')">{{ holidays.get(dayKey(arg.date)) }}</span>
          <span v-if="totalsByDay.get(dayKey(arg.date))" class="day-totals" :title="dayTitle(dayKey(arg.date))">
            <strong class="day-total" :data-day-billable="dayKey(arg.date)">{{ formatDuration(billableByDay.get(dayKey(arg.date)) ?? 0) }}</strong>
            <span class="day-all" :data-day-total="dayKey(arg.date)">{{ formatDuration(totalsByDay.get(dayKey(arg.date)) ?? 0) }}</span>
          </span>
          <span>{{ arg.dayNumberText }}</span>
        </span>
      </template>
      <template #eventContent="arg">
        <!-- Mentre si seleziona uno spazio vuoto il calendario disegna un'anteprima che non ha ancora una voce dietro. -->
        <div v-if="!arg.event.extendedProps.entry" class="entry entry-mirror">{{ arg.timeText }}</div>
        <div
          v-else
          class="entry"
          :class="entryClasses(arg.event.extendedProps.entry)"
          :style="{ '--client': entryColors(arg.event.extendedProps.entry).client, '--project': entryColors(arg.event.extendedProps.entry).project }"
          :data-entry="arg.event.id"
          :data-client-color="entryColors(arg.event.extendedProps.entry).client"
          :data-project-color="entryColors(arg.event.extendedProps.entry).project"
          :aria-label="entryLabel(arg.event.extendedProps.entry, arg.timeText)"
          @pointerenter="onEntryEnter($event, arg.event.extendedProps.entry)"
          @pointerleave="hideCard"
        >
          <span class="entry-head">
            <span class="entry-project">
              <svg v-if="arg.event.extendedProps.entry.invoicedOn" class="entry-lock" viewBox="0 0 12 14" :aria-label="t('calendar.invoicedMark')"><path d="M3 6V4a3 3 0 0 1 6 0v2h1.5v7h-9V6zm1.5 0h3V4a1.5 1.5 0 0 0-3 0z" fill="currentColor" /></svg>
              <span v-else-if="isFixed(arg.event.extendedProps.entry)" class="billable-mark fixed-mark" aria-hidden="true"><svg viewBox="0 0 12 12"><path d="M6 1 11 3.5v5L6 11 1 8.5v-5zM1 3.5 6 6l5-2.5M6 6v5" /></svg></span>
              <span v-else-if="arg.event.extendedProps.entry.billable" class="billable-mark" aria-hidden="true">€</span>
              <PersonalIcon v-if="arg.event.extendedProps.entry.clientPersonal" />
              {{ entryHeading(arg.event.extendedProps.entry) }}
            </span>
            <!-- Le ore della voce: l'orario si legge dalla posizione nella griglia, e sta nella scheda e nella finestra. -->
            <span class="entry-time entry-hours" data-entry-hours>{{ arg.isMirror ? movingHours(arg.event) : formatDuration(arg.event.extendedProps.entry.durationSeconds) }}</span>
          </span>
          <span class="entry-text">{{ arg.event.extendedProps.entry.description }}</span>
          <!-- Mentre si sposta o si allunga il blocco, FullCalendar ne disegna una copia: sopra di lei la fascia nuova. -->
          <span v-if="arg.isMirror && view !== MONTH_VIEW" class="drag-tip" data-drag-tip role="status">
            <span><strong>{{ movingRange(arg.event) }}</strong> · {{ movingHours(arg.event) }}</span>
            <span v-if="movingRange(arg.event) !== savedRange(arg.event.extendedProps.entry)" class="drag-tip-was">{{ t('calendar.wasRange', { range: savedRange(arg.event.extendedProps.entry) }) }}</span>
          </span>
        </div>
      </template>
    </FullCalendar>
  </main>

  <Teleport to="body">
    <div
      v-if="hoverCard && card"
      ref="cardElement"
      class="entry-card"
      role="tooltip"
      data-entry-card
      :style="{ left: `${hoverCard.left}px`, top: `${hoverCard.top}px`, visibility: hoverCard.placed ? 'visible' : 'hidden' }"
    >
      <h3 class="entry-card-title"><span v-if="card.hasProject" class="swatch swatch-duo" :style="{ '--client': card.colors.client, background: card.colors.project }" /><span v-else class="swatch" :style="{ background: card.colors.project }" /><PersonalIcon v-if="card.personal" />{{ card.title }}<span v-if="card.subtitle" class="muted"> · {{ card.subtitle }}</span></h3>
      <dl>
        <dt>{{ t('calendar.cardHours') }}</dt>
        <dd><strong class="entry-card-hours" data-card-hours>{{ card.duration }}</strong></dd>
        <dt>{{ t('calendar.cardTime') }}</dt>
        <dd>{{ card.when }}</dd>
        <dt>{{ t('calendar.cardBillable') }}</dt>
        <dd v-if="card.fixed"><span class="billable-mark fixed-mark"><svg viewBox="0 0 12 12"><path d="M6 1 11 3.5v5L6 11 1 8.5v-5zM1 3.5 6 6l5-2.5M6 6v5" /></svg></span> {{ t('calendar.cardYesFixed') }}</dd>
        <dd v-else-if="card.billable"><span class="billable-mark">€</span> {{ t('calendar.cardYes') }}<template v-if="card.rate"> · {{ card.rate }} · <strong>{{ card.amount }}</strong></template></dd>
        <dd v-else>{{ t('calendar.cardNo') }}</dd>
        <template v-if="card.state"><dt>{{ t('calendar.cardState') }}</dt><dd>{{ card.state }}</dd></template>
        <template v-if="card.task"><dt>{{ t('calendar.cardTask') }}</dt><dd>{{ card.task }}</dd></template>
        <template v-if="card.tags"><dt>{{ t('calendar.cardTags') }}</dt><dd>{{ card.tags }}</dd></template>
        <template v-if="card.contact"><dt>{{ t('calendar.cardContact') }}</dt><dd>{{ card.contact }}</dd></template>
      </dl>
      <p v-if="card.description">{{ card.description }}</p>
      <!-- La nota interna sta sotto la descrizione, con la sua etichetta: così non si scambia per testo che va al cliente. -->
      <p v-if="card.note" class="entry-card-note" data-entry-note><span class="entry-card-note-label">{{ t('calendar.cardNote') }}</span>{{ card.note }}</p>
    </div>
  </Teleport>

  <EntryDialog
    :request="dialog"
    :projects="projects"
    :tasks="tasks"
    :tags="tags"
    @close="dialog = null"
    @saved="onSaved"
    @failure="reportFailure"
  />
</template>
