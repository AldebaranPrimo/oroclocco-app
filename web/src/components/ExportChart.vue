<!--
  Vista «Grafico» della pagina «Esportazione»: con gli stessi filtri e gli stessi dati della tabella (l'anteprima calcolata
  dal servizio) mostra come le ore si distribuiscono nei giorni e fra i progetti, per vedere gli squilibri fra le settimane
  del mese da fatturare e riequilibrarli. In alto i totali del servizio (ore, ore fatturabili, importo). Una colonna per
  ogni giorno del periodo, sabati e domeniche compresi, con il totale sopra, giorno della settimana e numero sotto e il
  totale di ogni settimana in fondo; le festività nazionali (dal servizio) hanno la colonna rosata e il giorno in rosso
  come nel calendario, con il nome al passaggio del mouse sul giorno; la scala segue il giorno più carico, almeno 8 ore. Ogni colonna è fatta di un blocco
  per voce, alto quanto la sua durata e del colore del progetto (dal servizio): rigato con il lucchetto se fatturata, con il
  bordo tratteggiato se non fatturabile. Passando sopra un blocco si legge la voce; un clic, o Invio, la apre nella stessa
  finestra della tabella. Con il mouse (o una penna) un blocco si trascina su un altro giorno: la voce si sposta lì con lo
  stesso orario, dallo stesso salvataggio del calendario, e un avviso offre «Annulla»; le voci fatturate non si trascinano
  e sui dispositivi a tocco il trascinamento non c'è. La legenda dei progetti mette in evidenza un progetto con un clic.
  Il grafico c'è solo per periodi fino a tre mesi (92 giorni); altrimenti lo dice.
  Testi in locales/<lingua>/chart.json; giorni e mesi nella lingua attiva, festività nel Paese e nella lingua delle
  impostazioni, rilette quando cambiano (holidaysVersion).
  Props: preview (anteprima), from e to (estremi del periodo, AAAA-MM-GG; null se aperto).
  Eventi: open (riga da aprire nella finestra della voce), changed (una voce è stata spostata o riportata indietro: rileggere),
  dragging (vero durante un trascinamento: la pagina rimanda le riletture dal vivo alla fine).
-->
<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, onMounted, reactive, ref, shallowRef, watch } from 'vue'
import { I18nT, useI18n } from 'vue-i18n'
import Toast from 'openvue/toast'
import { useToast } from 'openvue/usetoast'
import { api, type Entry, type ExportClientGroup, type ExportLine, type ExportPreview, type ExportProjectPreview } from '../api'
import { holidaysVersion, intlLocale } from '../i18n'
import { clientLabel, colorOrNeutral, formatAmount, fullLabel, useFailureToast } from '../shared'
import { addDays, formatDate, formatDuration, formatPeriod, formatShortWeekday } from '../time'

const props = defineProps<{ preview: ExportPreview; from: string | null; to: string | null }>()
const emit = defineEmits<{ open: [line: ExportLine]; changed: []; dragging: [active: boolean] }>()

const { t } = useI18n()
const toast = useToast()
const reportFailure = useFailureToast()

/** Periodo più lungo con il grafico: tre mesi, cioè 92 giorni compresi gli estremi. */
const MAX_DAYS = 92
/** Gruppo dell'avviso dello spostamento, con «Annulla», distinto dagli avvisi comuni della pagina. */
const TOAST_GROUP = 'export-chart'

/** Una voce nel grafico: la riga dell'anteprima con il suo progetto e il suo cliente, e il giorno in cui si disegna. */
interface ChartItem { line: ExportLine; project: ExportProjectPreview; client: ExportClientGroup; day: string }

// Spostamenti appena chiesti: il blocco sta già nel giorno nuovo finché arriva l'anteprima riletta. Un rifiuto lo riporta
// indietro; settled raccoglie quelli salvati, che spariscono alla prima anteprima nuova.
const pending = reactive(new Map<number, string>())
const settled = new Set<number>()
watch(() => props.preview, () => {
  for (const id of settled) pending.delete(id)
  settled.clear()
})

// Nomi brevi di giorni e mesi nella lingua attiva: i formattatori si rifanno a ogni cambio di lingua.
const weekdayName = computed(() => new Intl.DateTimeFormat(intlLocale(), { timeZone: 'UTC', weekday: 'short' }))
const monthName = computed(() => new Intl.DateTimeFormat(intlLocale(), { timeZone: 'UTC', month: 'short' }))
const asDate = (day: string) => new Date(`${day}T00:00:00Z`)
/** Giorno della settimana breve di una data AAAA-MM-GG, per esempio «lun». */
const weekday = (day: string) => weekdayName.value.format(asDate(day))
/** Posizione nella settimana, da 0 (lunedì) a 6 (domenica). */
const weekdayIndex = (day: string) => (asDate(day).getUTCDay() + 6) % 7
const dayNumber = (day: string) => Number(day.slice(8, 10))
const month = (day: string) => monthName.value.format(asDate(day))
const daysBetween = (first: string, last: string) => Math.round((asDate(last).getTime() - asDate(first).getTime()) / 86_400_000)
/** Ore e minuti di un orario con lo scostamento, per esempio «09:30». */
const clock = (instant: string) => instant.slice(11, 16)

/** Giorni del periodo, null se il periodo è aperto o più lungo di tre mesi: allora il grafico non c'è. */
const days = computed<string[] | null>(() => {
  if (!props.from || !props.to || props.to < props.from) return null
  const count = daysBetween(props.from, props.to) + 1
  if (count > MAX_DAYS) return null
  return Array.from({ length: count }, (_, index) => addDays(props.from!, index))
})

const items = computed<ChartItem[]>(() => props.preview.clients.flatMap((client) => client.projects.flatMap((project) =>
  project.lines.map((line) => ({ line, project, client, day: pending.get(line.id) ?? line.start.slice(0, 10) })))))

/** Voci di ogni giorno, dalla prima del mattino: nella colonna si impilano dal basso. */
const byDay = computed(() => {
  const map = new Map<string, ChartItem[]>()
  for (const item of items.value) map.set(item.day, [...(map.get(item.day) ?? []), item])
  for (const list of map.values()) list.sort((a, b) => a.line.start.slice(11).localeCompare(b.line.start.slice(11)))
  return map
})
const daySeconds = (day: string) => (byDay.value.get(day) ?? []).reduce((sum, item) => sum + item.line.seconds, 0)

/** Ore della scala: il giorno più carico del periodo arrotondato alle due ore, almeno otto. */
const scaleHours = computed(() => Math.max(8, Math.ceil(Math.max(0, ...(days.value ?? []).map(daySeconds)) / 7200) * 2))
const axisMarks = computed(() => Array.from({ length: scaleHours.value / 2 }, (_, index) => (index + 1) * 2))
/** Altezza di un blocco in percentuale della colonna; l'altezza minima, per poterlo cliccare, la dà il foglio di stile. */
const blockHeight = (item: ChartItem) => `${(item.line.seconds / (scaleHours.value * 3600)) * 100}%`
/** Altezza delle colonne in pixel, la stessa di --plot in styles.css: serve solo a capire se il lucchetto ci sta. */
const PLOT_PX = 300
const showLock = (item: ChartItem) => item.line.invoicedOn !== null && (item.line.seconds / (scaleHours.value * 3600)) * PLOT_PX >= 16

/** Settimane da lunedì a domenica, tagliate al periodo. */
const weeks = computed(() => {
  const result: string[][] = []
  for (const day of days.value ?? []) {
    if (result.length === 0 || weekdayIndex(day) === 0) result.push([])
    result[result.length - 1].push(day)
  }
  return result
})
function weekLabel(week: string[]): string {
  const first = week[0]
  const last = week[week.length - 1]
  if (first === last) return `${dayNumber(first)} ${month(first)}`
  return month(first) === month(last)
    ? `${dayNumber(first)}–${dayNumber(last)} ${month(first)}`
    : `${dayNumber(first)} ${month(first)} – ${dayNumber(last)} ${month(last)}`
}
const weekSeconds = (week: string[]) => week.reduce((sum, day) => sum + daySeconds(day), 0)
const multiMonth = computed(() => days.value !== null && days.value[0].slice(0, 7) !== days.value[days.value.length - 1].slice(0, 7))
/*
  Festività nazionali del periodo, dal servizio, nel Paese e nella lingua delle impostazioni: data 'AAAA-MM-GG' → nome;
  più feste nello stesso giorno hanno i nomi uniti da virgola, come nel calendario. Si rileggono quando cambia il periodo
  e quando cambiano Paese o lingua (holidaysVersion); vale solo l'ultima risposta. Un errore lascia il grafico com'è,
  senza festività, e compare come gli altri errori della pagina.
*/
const holidays = shallowRef(new Map<string, string>())
let holidayRequest = 0
watch([days, holidaysVersion], async ([list]) => {
  const current = ++holidayRequest
  if (!list) return
  try {
    const loaded = await api.holidays(list[0], list[list.length - 1])
    if (current !== holidayRequest) return
    const next = new Map<string, string>()
    for (const holiday of loaded) next.set(holiday.date, next.has(holiday.date) ? `${next.get(holiday.date)}, ${holiday.name}` : holiday.name)
    holidays.value = next
  } catch (failure) {
    if (current === holidayRequest) reportFailure(failure)
  }
}, { immediate: true })

/** Classi comuni alle celle di un giorno: inizio di settimana (separazione), fine settimana e festività (fondo distinto). */
const dayClass = (day: string, index: number) => ({
  'chart-week-start': weekdayIndex(day) === 0 && index > 0,
  'chart-weekend': weekdayIndex(day) >= 5,
  'chart-holiday': holidays.value.has(day),
})

/** Progetti della legenda, dal più carico, con il loro cliente. */
const legend = computed(() => props.preview.clients
  .flatMap((client) => client.projects.map((project) => ({ project, client })))
  .sort((a, b) => b.project.seconds - a.project.seconds))
const clientName = (client: ExportClientGroup) => client.clientFullName || clientLabel(client.clientName)
const share = (seconds: number) => (props.preview.seconds > 0 ? Math.round((seconds / props.preview.seconds) * 100) : 0)
/** Importo del progetto nella legenda: «non fatturabile» se non ha ore fatturabili, «forfait» se è a forfait. */
function legendAmount(project: ExportProjectPreview): string {
  if (project.billableSeconds === 0) return t('chart.notBillable')
  return project.billingType === 'FIXED' ? t('common.fixed.plain') : formatAmount(project.amount)
}

// Progetto in evidenza dalla legenda; torna a tutti se sparisce dai dati.
const focus = ref<number | null>(null)
watch(legend, (entries) => {
  if (focus.value !== null && !entries.some((entry) => entry.project.projectId === focus.value)) focus.value = null
})
const toggleFocus = (projectId: number) => { focus.value = focus.value === projectId ? null : projectId }

/** Descrizione completa del blocco per chi usa la tastiera o un lettore di schermo. */
function blockLabel(item: ChartItem): string {
  const { line, project } = item
  const key = line.invoicedOn ? 'chart.blockInvoiced' : line.billable ? 'chart.block' : 'chart.blockUnbillable'
  return t(key, {
    project: fullLabel(project.name, project.fullName),
    day: formatShortWeekday(item.day),
    time: `${clock(line.start)}–${clock(line.end)}`,
    hours: formatDuration(line.seconds),
    description: line.description || t('chart.noDescriptionInline'),
  })
}

// Suggerimento al passaggio sopra un blocco, o al suo arrivo con la tastiera; si nasconde durante un trascinamento.
const tipItem = shallowRef<ChartItem | null>(null)
const tipElement = ref<HTMLElement | null>(null)
const tipPosition = ref<{ left: string; top: string } | null>(null)

async function showTip(item: ChartItem, target: HTMLElement): Promise<void> {
  if (drag.value?.started) return
  tipItem.value = item
  tipPosition.value = null
  await nextTick()
  const tip = tipElement.value
  if (!tip || tipItem.value !== item) return
  const box = target.getBoundingClientRect()
  const left = Math.min(Math.max(8, box.left + box.width / 2 - tip.offsetWidth / 2), window.innerWidth - tip.offsetWidth - 8)
  const above = box.top - tip.offsetHeight - 8
  tipPosition.value = { left: `${left}px`, top: `${above < 8 ? box.bottom + 8 : above}px` }
}
const hideTip = () => { tipItem.value = null }

function onPointerEnter(event: PointerEvent, item: ChartItem): void {
  if (event.pointerType === 'mouse') void showTip(item, event.currentTarget as HTMLElement)
}
function onFocus(event: FocusEvent, item: ChartItem): void {
  const target = event.currentTarget as HTMLElement
  if (target.matches(':focus-visible')) void showTip(item, target)
}

/*
  Trascinamento, solo con il mouse o una penna: su un dispositivo a tocco il dito scorre la pagina e un clic apre la voce,
  nient'altro («per non fare danni»). Il gesto parte dopo qualche pixel di movimento, così un clic resta un clic; il clic
  che il browser manda a fine gesto si ignora.
*/
interface DragState {
  item: ChartItem
  pointerId: number
  x: number
  y: number
  offsetX: number
  offsetY: number
  width: number
  height: number
  started: boolean
  blocked: boolean
  left: number
  top: number
  target: string | null
}
const DRAG_THRESHOLD = 6
const drag = ref<DragState | null>(null)
const root = ref<HTMLElement | null>(null)
let suppressClick = false

function onPointerDown(event: PointerEvent, item: ChartItem): void {
  suppressClick = false
  if (event.button !== 0 || (event.pointerType !== 'mouse' && event.pointerType !== 'pen')) return
  const box = (event.currentTarget as HTMLElement).getBoundingClientRect()
  drag.value = {
    item, pointerId: event.pointerId, x: event.clientX, y: event.clientY, offsetX: event.clientX - box.left, offsetY: event.clientY - box.top,
    width: box.width, height: box.height, started: false, blocked: false, left: box.left, top: box.top, target: null,
  }
}

/** Giorno della colonna sotto il puntatore, solo dentro questo grafico. */
function dayAt(x: number, y: number): string | null {
  const element = document.elementFromPoint(x, y)?.closest<HTMLElement>('[data-chart-day]')
  return element && root.value?.contains(element) ? element.dataset.chartDay ?? null : null
}

function onPointerMove(event: PointerEvent): void {
  const state = drag.value
  if (!state || event.pointerId !== state.pointerId) return
  if (!state.started) {
    if (Math.abs(event.clientX - state.x) + Math.abs(event.clientY - state.y) < DRAG_THRESHOLD) return
    state.started = true
    hideTip()
    // Una voce fatturata non si sposta: il gesto finisce senza effetto, con un avviso al rilascio.
    state.blocked = state.item.line.invoicedOn !== null
    if (!state.blocked) {
      document.body.classList.add('chart-dragging')
      emit('dragging', true)
    }
  }
  if (state.blocked) return
  event.preventDefault()
  state.left = event.clientX - state.offsetX
  state.top = event.clientY - state.offsetY
  state.target = dayAt(event.clientX, event.clientY)
}

/** Chiude il gesto; restituisce lo stato che aveva, per decidere cosa fare. */
function endDrag(): DragState | null {
  const state = drag.value
  drag.value = null
  if (state?.started) {
    // Il clic che segue il rilascio non deve aprire la voce; uno successivo sì.
    suppressClick = true
    window.setTimeout(() => { suppressClick = false })
    if (!state.blocked) {
      document.body.classList.remove('chart-dragging')
      emit('dragging', false)
    }
  }
  return state
}

function onPointerUp(event: PointerEvent): void {
  const state = drag.value
  if (!state || event.pointerId !== state.pointerId) return
  endDrag()
  if (!state.started) return
  if (state.blocked) {
    toast.add({ severity: 'info', summary: t('chart.lockedTitle'), detail: t('chart.lockedDetail'), life: 5000 })
    return
  }
  const target = dayAt(event.clientX, event.clientY)
  if (target && target !== state.item.day) void move(state.item, target)
}

const cancelDrag = () => { endDrag() }
function onKeyDown(event: KeyboardEvent): void {
  if (event.key === 'Escape' && drag.value?.started) endDrag()
}

onMounted(() => {
  window.addEventListener('pointermove', onPointerMove)
  window.addEventListener('pointerup', onPointerUp)
  window.addEventListener('pointercancel', cancelDrag)
  window.addEventListener('keydown', onKeyDown)
  window.addEventListener('scroll', hideTip, true)
})
onBeforeUnmount(() => {
  endDrag()
  window.removeEventListener('pointermove', onPointerMove)
  window.removeEventListener('pointerup', onPointerUp)
  window.removeEventListener('pointercancel', cancelDrag)
  window.removeEventListener('keydown', onKeyDown)
  window.removeEventListener('scroll', hideTip, true)
})

function onBlockClick(item: ChartItem): void {
  if (suppressClick) return
  hideTip()
  emit('open', item.line)
}

/** Vero se un'altra voce conclusa occupa una parte dello stesso tempo della voce spostata. */
const overlaps = (moved: Entry, other: Entry) => other.id !== moved.id && other.end !== null && moved.end !== null
  && new Date(other.start) < new Date(moved.end) && new Date(moved.start) < new Date(other.end)

/**
 * Sposta la voce al giorno indicato con lo stesso orario e la stessa durata, con la modifica della voce usata anche dal
 * calendario: le regole del servizio (voce fatturata bloccata, orari validi) restano quelle. Gli orari si mandano senza
 * scostamento, nel fuso dell'utente, come fa la finestra della voce. Se il servizio rifiuta, il blocco torna dov'era e
 * si mostra il suo messaggio. Dopo lo spostamento un avviso con «Annulla» dice dove è finita e se nel giorno di arrivo si
 * sovrappone a un'altra voce, qualunque siano i filtri.
 */
async function move(item: ChartItem, day: string): Promise<void> {
  const { line } = item
  const span = daysBetween(line.start.slice(0, 10), line.end.slice(0, 10))
  const start = `${day}T${line.start.slice(11, 19)}`
  const end = `${addDays(day, span)}T${line.end.slice(11, 19)}`
  pending.set(line.id, day)
  let moved: Entry
  try {
    moved = await api.updateEntry(line.id, { start, end })
  } catch (failure) {
    pending.delete(line.id)
    reportFailure(failure)
    return
  }
  settled.add(line.id)
  emit('changed')
  let clash = false
  try {
    const neighbours = await api.entries(addDays(day, -1), addDays(day, span))
    clash = neighbours.some((other) => overlaps(moved, other))
  } catch (failure) {
    reportFailure(failure)
  }
  toast.removeGroup(TOAST_GROUP)
  const toastId = toast.add({
    group: TOAST_GROUP,
    severity: clash ? 'warn' : 'success',
    summary: t('chart.moved'),
    detail: t(clash ? 'chart.movedClash' : 'chart.movedDetail', { day: formatShortWeekday(day), time: `${clock(line.start)}–${clock(line.end)}` }),
    life: 8000,
  })
  lastMove.value = { toastId, id: line.id, start: line.start, end: line.end }
}

/** Ultimo spostamento, che l'avviso con quell'id può annullare: la voce e i suoi orari di prima, con lo scostamento. */
const lastMove = shallowRef<{ toastId: string | number; id: number; start: string; end: string } | null>(null)

/** Riporta la voce dov'era, con gli orari di prima completi di scostamento. */
async function undo(): Promise<void> {
  toast.removeGroup(TOAST_GROUP)
  const previous = lastMove.value
  lastMove.value = null
  if (!previous) return
  try {
    await api.updateEntry(previous.id, { start: previous.start, end: previous.end })
    emit('changed')
  } catch (failure) {
    reportFailure(failure)
  }
}
</script>

<template>
  <div ref="root" class="chart" data-export-chart>
    <div class="chart-sum" data-chart-totals>
      <div><span class="muted">{{ t('chart.totalHours') }}</span><strong data-chart-total>{{ formatDuration(preview.seconds) }}</strong></div>
      <div><span class="muted">{{ t('chart.billableHours') }}</span><strong data-chart-billable>{{ formatDuration(preview.billableSeconds) }}</strong></div>
      <div class="chart-sum-amount"><span class="muted">{{ t('chart.amount') }}</span><strong data-chart-amount>{{ formatAmount(preview.amount) }}</strong></div>
      <span class="chart-sum-when">{{ formatPeriod({ from, to }) }} · {{ t('chart.entries', preview.entries) }}</span>
    </div>

    <p v-if="days === null" class="chart-message" data-chart-limit>{{ t('chart.tooLong') }}</p>
    <p v-else-if="preview.entries === 0" class="billing-empty" data-chart-empty>{{ t('chart.empty') }}</p>
    <template v-else>
      <div class="chart-area">
        <div class="chart-scroll">
          <div
            class="chart-grid"
            :style="{ gridTemplateColumns: `34px repeat(${days.length}, minmax(24px, 1fr))`, '--steps': scaleHours / 2 }"
          >
            <!-- Prima riga: totale del giorno sopra la colonna. -->
            <div class="chart-axis" />
            <div v-for="(day, index) in days" :key="`total-${day}`" class="chart-day-total" :class="dayClass(day, index)">
              {{ daySeconds(day) ? formatDuration(daySeconds(day)) : '' }}
            </div>

            <!-- Seconda riga: asse delle ore e colonne dei giorni, un blocco per voce impilato dal basso. -->
            <div class="chart-axis chart-axis-plot" aria-hidden="true">
              <span v-for="mark in axisMarks" :key="mark" :style="{ bottom: `${(mark / scaleHours) * 100}%` }">{{ t('chart.axisHours', { hours: mark }) }}</span>
            </div>
            <div
              v-for="(day, index) in days"
              :key="`column-${day}`"
              class="chart-column"
              :class="[dayClass(day, index), { 'chart-drop': drag?.started && !drag.blocked && drag.target === day }]"
              :data-chart-day="day"
              role="group"
              :aria-label="holidays.has(day)
                ? t('chart.dayHoliday', { day: formatShortWeekday(day), holiday: holidays.get(day), hours: formatDuration(daySeconds(day)) })
                : t('chart.day', { day: formatShortWeekday(day), hours: formatDuration(daySeconds(day)) })"
            >
              <button
                v-for="item in byDay.get(day) ?? []"
                :key="item.line.id"
                type="button"
                class="chart-block"
                :class="{
                  'chart-invoiced': item.line.invoicedOn !== null,
                  'chart-unbillable': !item.line.billable,
                  'chart-dim': focus !== null && focus !== item.project.projectId,
                  'chart-dragged': drag?.started && !drag.blocked && drag.item.line.id === item.line.id,
                }"
                :style="{ height: blockHeight(item), '--project': colorOrNeutral(item.project.color) }"
                :data-chart-entry="item.line.id"
                :aria-label="blockLabel(item)"
                @click="onBlockClick(item)"
                @pointerdown="onPointerDown($event, item)"
                @pointerenter="onPointerEnter($event, item)"
                @pointerleave="hideTip"
                @focus="onFocus($event, item)"
                @blur="hideTip"
              >
                <svg v-if="showLock(item)" class="chart-lock" viewBox="0 0 12 14" aria-hidden="true"><path d="M3 6V4a3 3 0 0 1 6 0v2h1.5v7h-9V6zm1.5 0h3V4a1.5 1.5 0 0 0-3 0z" fill="currentColor" /></svg>
              </button>
            </div>

            <!-- Terza riga: giorno della settimana e numero, con il mese al primo giorno di ogni mese se il periodo ne copre più d'uno. -->
            <div class="chart-axis" />
            <div
              v-for="(day, index) in days"
              :key="`label-${day}`"
              class="chart-day-label"
              :class="dayClass(day, index)"
              :data-chart-label="day"
              :title="holidays.get(day)"
            >
              <span>{{ weekday(day) }}</span>
              <b>{{ dayNumber(day) }}</b>
              <small v-if="multiMonth && (dayNumber(day) === 1 || index === 0)">{{ month(day) }}</small>
            </div>

            <!-- Quarta riga: totale di ogni settimana. -->
            <div class="chart-axis chart-axis-week">{{ t('chart.week') }}</div>
            <div
              v-for="(week, index) in weeks"
              :key="`week-${week[0]}`"
              class="chart-week"
              :class="{ 'chart-week-start': index > 0 }"
              :style="{ gridColumn: `span ${week.length}` }"
              :title="t('chart.weekTitle', { week: weekLabel(week), hours: formatDuration(weekSeconds(week)) })"
              data-chart-week
            >
              <b>{{ formatDuration(weekSeconds(week)) }}</b>
              <span>{{ weekLabel(week) }}</span>
            </div>
          </div>
        </div>
      </div>

      <div class="chart-legend" data-chart-legend>
        <div class="chart-legend-list">
          <button
            v-for="{ project, client } in legend"
            :key="project.projectId"
            type="button"
            class="chart-legend-item"
            :class="{ 'chart-dim': focus !== null && focus !== project.projectId }"
            :style="{ '--project': colorOrNeutral(project.color) }"
            :aria-pressed="focus === project.projectId"
            :title="fullLabel(project.name, project.fullName)"
            :data-chart-project="project.name"
            @click="toggleFocus(project.projectId)"
          >
            <span class="chart-swatch" />
            <!-- Come nella tabella: la denominazione completa, se c'è, con la sigla accanto in grigio. -->
            <span class="chart-legend-name" data-chart-legend-name>
              <template v-if="project.fullName">{{ project.fullName }} <span class="muted">{{ project.name }}</span></template>
              <template v-else>{{ project.name }}</template>
              <small>{{ clientName(client) }}</small>
            </span>
            <span class="chart-legend-hours">{{ formatDuration(project.seconds) }} <span class="muted">{{ share(project.seconds) }}%</span></span>
            <span class="chart-legend-amount">{{ legendAmount(project) }}</span>
          </button>
        </div>
        <div class="chart-legend-key">
          <span><i class="chart-key-invoiced" />{{ t('chart.keyInvoiced') }}</span>
          <span><i class="chart-key-unbillable" />{{ t('chart.keyUnbillable') }}</span>
          <button v-if="focus !== null" type="button" class="link chart-legend-clear" @click="focus = null">{{ t('chart.showAll') }}</button>
          <span v-else>{{ t('chart.focusHint') }}</span>
        </div>
      </div>
    </template>

    <Teleport to="body">
      <div
        v-if="tipItem"
        ref="tipElement"
        class="chart-tip"
        role="tooltip"
        :style="tipPosition ?? { left: '0px', top: '0px', visibility: 'hidden' }"
        data-chart-tip
      >
        <div class="chart-tip-project" :style="{ '--project': colorOrNeutral(tipItem.project.color) }">
          <i />{{ tipItem.project.fullName || tipItem.project.name }}
          <span class="muted"><template v-if="tipItem.project.fullName">{{ tipItem.project.name }} · </template>{{ clientName(tipItem.client) }}</span>
        </div>
        <div class="chart-tip-description">{{ tipItem.line.description || t('chart.noDescription') }}</div>
        <I18nT keypath="chart.tipWhen" tag="div" class="muted" scope="global">
          <template #day>{{ formatShortWeekday(tipItem.day) }}</template>
          <template #time>{{ clock(tipItem.line.start) }}–{{ clock(tipItem.line.end) }}</template>
          <template #hours><b>{{ formatDuration(tipItem.line.seconds) }}</b></template>
        </I18nT>
        <div v-if="tipItem.line.invoicedOn" class="chart-tip-invoiced">
          {{ tipItem.line.invoiceReference
            ? t('chart.tipInvoicedReference', { date: formatDate(tipItem.line.invoicedOn), reference: tipItem.line.invoiceReference })
            : t('chart.tipInvoiced', { date: formatDate(tipItem.line.invoicedOn) }) }}
        </div>
        <div v-else-if="!tipItem.line.billable" class="muted">{{ t('chart.tipNotBillable') }}</div>
      </div>

      <!-- Copia del blocco che segue il puntatore durante il trascinamento. -->
      <div
        v-if="drag?.started && !drag.blocked"
        class="chart-ghost"
        :class="{ 'chart-unbillable': !drag.item.line.billable }"
        :style="{ left: `${drag.left}px`, top: `${drag.top}px`, width: `${drag.width}px`, height: `${drag.height}px`, '--project': colorOrNeutral(drag.item.project.color) }"
        aria-hidden="true"
      />
    </Teleport>

    <Toast :group="TOAST_GROUP" position="bottom-center">
      <template #message="{ message }">
        <div class="p-toast-message-text" data-chart-toast>
          <span class="p-toast-summary">{{ message.summary }}</span>
          <div class="p-toast-detail">{{ message.detail }}</div>
          <button v-if="lastMove && message.id === lastMove.toastId" type="button" class="link chart-undo" @click="undo">{{ t('chart.undo') }}</button>
        </div>
      </template>
    </Toast>
  </div>
</template>
