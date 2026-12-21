<!--
  Pagina «Diario»: tutto ciò che è stato fatto su un progetto, dalla voce più recente alla più vecchia. Si sceglie il
  progetto (archiviati compresi, in fondo): senza cliente scelto la tendina li ha tutti, raggruppati per cliente, e il
  progetto scelto imposta il suo cliente; con il cliente scelto ha solo i suoi, e togliendo il cliente si torna all'elenco
  completo. Con «+ affianca un altro progetto» si aggiungono altri progetti dello stesso cliente, e allora ogni voce mostra
  il suo progetto con il pallino del colore.
  In alto i totali (tutte, da fatturare con l'importo, fatturate, non fatturabili se ci sono) e quando sono state fatte la
  prima e l'ultima voce; sotto i mesi solari, dal più recente, ognuno con voci, ore, una barretta delle quote e le ore per
  stato. I mesi si aprono e si chiudono: di partenza sono aperti il più recente e quelli con ore ancora da fatturare;
  «apri tutti i mesi» li apre tutti e «chiudi i mesi già fatturati» torna alla situazione di partenza. Ogni voce porta
  giorno, orario, descrizione, etichette, ore e stato, con gli stessi segni del calendario: € oro da fatturare (il pacchetto
  per i progetti a forfait), oro rigato con il lucchetto fatturata, tratteggio grigio non fatturabile. «Mostra» filtra per
  stato; «Note interne» mostra la nota interna sotto la descrizione. Della descrizione si vede la prima riga, troncata se non
  ci sta; se c'è altro, una freccetta accanto la apre e la richiude, e «Descrizioni complete» le apre o le richiude tutte.
  Un clic su una voce apre la sua finestra (EntryDialog), dove le voci fatturate restano bloccate; da tastiera la apre il
  pulsante del giorno.
  Voci, mesi, totali, importi e colori li calcola il servizio (GET /api/diary, ProjectDiaryService): qui si mostrano soltanto.
  La pagina si rilegge da sola quando i dati cambiano (useLiveReload): scelte, mesi e descrizioni aperti o chiusi a mano
  restano come sono, un mese comparso nel frattempo segue la regola di partenza. Cambiando progetti o filtro i mesi
  ripartono dalla regola; cambiando progetti le descrizioni tornano tutte chiuse.
  I testi stanno in locales/<lingua>/diary.json; giorni e mesi seguono la lingua attiva.
-->
<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, onUpdated, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import Select from 'openvue/select'
import SelectButton from 'openvue/selectbutton'
import ToggleSwitch from 'openvue/toggleswitch'
import { api, type Client, type DiaryEntry, type DiaryMonth, type DiaryStatus, type DiaryTotals, type Project, type ProjectDiary, type ProjectTask, type Tag } from '../api'
import { intlLocale } from '../i18n'
import { useLiveReload } from '../live'
import { ageLabel, daysBetween, formatShortDay } from '../overview'
import { clientLabel, colorOrNeutral, formatAmount, fullLabel, useFailureToast, type Choice } from '../shared'
import { formatDuration, formatMonthYear, today } from '../time'
import EntryDialog, { type DialogRequest } from './EntryDialog.vue'
import MenuButton from './MenuButton.vue'
import PersonalIcon from './PersonalIcon.vue'

const { t } = useI18n()
const reportFailure = useFailureToast()

/** Scelte di «Mostra»; 'ALL' vale «tutte» (un valore e non null, perché la scelta a pulsanti tratta null come «nessuna scelta»). */
type StatusFilter = DiaryStatus | 'ALL'
const STATUSES: StatusFilter[] = ['ALL', 'TO_INVOICE', 'INVOICED']
const statusOptions = computed(() => STATUSES.map((value) => ({ value, label: t(`diary.status.${value}`) })))

const clients = ref<Client[]>([])
const projects = ref<Project[]>([])
const clientId = ref<number | null>(null)
const projectId = ref<number | null>(null)
// Progetti affiancati a quello scelto, nell'ordine in cui sono stati aggiunti.
const extraIds = ref<number[]>([])
// Vero mentre si sceglie il progetto da affiancare: al posto del collegamento compare la sua tendina.
const adding = ref(false)
const status = ref<StatusFilter>('ALL')
const showNotes = ref(false)
const diary = ref<ProjectDiary | null>(null)
// Mesi già mostrati (AAAA-MM) e se sono aperti: solo per quelli nuovi vale la regola di partenza.
const openMonths = ref(new Map<string, boolean>())

const archivedLabel = (label: string, archived: boolean) => (archived ? t('diary.archived', { label }) : label)
/** Elementi attivi prima, archiviati in fondo; dentro ciascun gruppo resta l'ordine del servizio (per nome). */
const activeFirst = <T extends { archived: boolean }>(items: T[]): T[] => [...items.filter((item) => !item.archived), ...items.filter((item) => item.archived)]

const clientOptions = computed<Choice[]>(() => activeFirst(clients.value)
  .map((client) => ({ id: client.id, label: archivedLabel(fullLabel(client.name, client.fullName), client.archived), personal: client.personal })))

/** Scelta di un progetto nelle tendine; client è il nome del cliente, perché la ricerca trovi i progetti anche per cliente. */
interface ProjectChoice extends Choice { client: string }
/** Gruppo della tendina dei progetti senza cliente scelto: il cliente (o «Senza cliente») e i suoi progetti. */
interface ProjectGroup { label: string; personal: boolean; items: ProjectChoice[] }

/**
 * Progetti di un cliente (null: quelli senza cliente), archiviati compresi e in fondo, con le etichette «sigla —
 * denominazione».
 */
function projectsOf(id: number | null): ProjectChoice[] {
  const client = id === null ? clientLabel(null) : clientOptions.value.find((option) => option.id === id)?.label ?? ''
  return activeFirst(projects.value.filter((project) => project.clientId === id)).map((project) => ({
    id: project.id,
    label: archivedLabel(fullLabel(project.name, project.fullName), project.archived),
    personal: project.clientPersonal,
    client,
  }))
}

/** Progetti del cliente scelto. */
const projectOptions = computed(() => projectsOf(clientId.value))
/** Senza cliente scelto, tutti i progetti sotto il loro cliente, nell'ordine della tendina dei clienti; «Senza cliente» in fondo. */
const projectGroups = computed<ProjectGroup[]>(() => [
  ...clientOptions.value.map((client) => ({ label: client.label, personal: client.personal ?? false, items: projectsOf(client.id) })),
  { label: clientLabel(null), personal: false, items: projectsOf(null) },
].filter((group) => group.items.length > 0))

const mainProject = computed(() => projects.value.find((project) => project.id === projectId.value))
const selectedIds = computed(() => (projectId.value === null ? [] : [projectId.value, ...extraIds.value]))
const multi = computed(() => selectedIds.value.length > 1)
const extraProjects = computed(() => extraIds.value
  .map((id) => projects.value.find((project) => project.id === id))
  .filter((project): project is Project => project !== undefined))
/** Progetti dello stesso cliente del progetto scelto (o, se non ne ha, senza cliente) che si possono ancora affiancare. */
const extraOptions = computed(() => (mainProject.value ? projectsOf(mainProject.value.clientId) : [])
  .filter((option) => !selectedIds.value.includes(option.id)))

// Un altro cliente, o il cliente tolto, riparte da capo, salvo quando è il cliente del progetto appena scelto.
watch(clientId, (id) => {
  if (mainProject.value?.clientId === id) return
  projectId.value = null
  extraIds.value = []
  adding.value = false
})
// Un altro progetto riparte da un progetto solo e porta nella tendina il suo cliente.
watch(projectId, () => {
  extraIds.value = []
  adding.value = false
  if (mainProject.value) clientId.value = mainProject.value.clientId
})

function addExtra(id: number | null): void {
  if (id !== null && !extraIds.value.includes(id)) extraIds.value = [...extraIds.value, id]
  adding.value = false
}

function removeExtra(id: number): void {
  extraIds.value = extraIds.value.filter((extra) => extra !== id)
}

/** Regola di partenza di un mese: aperto se è il più recente o se ha ancora ore da fatturare. */
const startsOpen = (month: DiaryMonth, index: number) => index === 0 || month.totals.toInvoiceSeconds > 0
const isOpen = (month: string) => openMonths.value.get(month) ?? false

function toggleMonth(month: string): void {
  openMonths.value.set(month, !isOpen(month))
}

/** Riporta tutti i mesi mostrati alla regola di partenza. */
function resetMonths(): void {
  openMonths.value = new Map((diary.value?.months ?? []).map((month, index) => [month.month, startsOpen(month, index)]))
}

/**
 * Comando sui mesi: «apri tutti i mesi» se qualcuno è chiuso, «chiudi i mesi già fatturati» (ritorno alla situazione di
 * partenza) se sono tutti aperti e la partenza ne chiude qualcuno; null quando non cambierebbe nulla o c'è un mese solo.
 */
const monthsAction = computed<{ label: string; run: () => void } | null>(() => {
  const months = diary.value?.months ?? []
  if (months.length <= 1) return null
  if (!months.every((month) => isOpen(month.month))) {
    return { label: t('diary.openAllMonths'), run: () => { for (const month of months) openMonths.value.set(month.month, true) } }
  }
  return months.every(startsOpen) ? null : { label: t('diary.closeInvoicedMonths'), run: resetMonths }
})

// Voci con la descrizione aperta per intero; di partenza nessuna.
const openDescriptions = ref(new Set<number>())
// Voci la cui descrizione non sta in una riga anche senza a capo: lo dice la misura nella pagina (measureDescriptions).
const clippedDescriptions = ref(new Set<number>())
const diaryPage = ref<HTMLElement | null>(null)

const descriptionOf = (line: DiaryEntry) => line.entry.description.trim()
/** Testo mostrato: tutta la descrizione se è aperta, altrimenti la prima riga. */
const shownDescription = (line: DiaryEntry) => (isDescriptionOpen(line) ? descriptionOf(line) : descriptionOf(line).split('\n')[0])
const isDescriptionOpen = (line: DiaryEntry) => openDescriptions.value.has(line.entry.id)
/** Vero se la descrizione ha altro oltre la prima riga visibile: più righe, o una riga sola che non ci sta. */
const hasMore = (line: DiaryEntry) => descriptionOf(line).includes('\n') || clippedDescriptions.value.has(line.entry.id)

function toggleDescription(line: DiaryEntry): void {
  if (!openDescriptions.value.delete(line.entry.id)) openDescriptions.value.add(line.entry.id)
}

const allEntries = computed(() => (diary.value?.months ?? []).flatMap((month) => month.entries))
/** Interruttore «Descrizioni complete»: acceso quando ogni descrizione con altro è aperta; acceso le apre tutte, spento le richiude. */
const allDescriptions = computed({
  get: () => openDescriptions.value.size > 0 && allEntries.value.every((line) => !hasMore(line) || isDescriptionOpen(line)),
  set: (open: boolean) => { openDescriptions.value = new Set(open ? allEntries.value.map((line) => line.entry.id) : []) },
})

/**
 * Misura le descrizioni mostrate: chiusa, una descrizione è troncata se il testo è più largo dello spazio; aperta, se va
 * su più righe. Le voci non mostrate (mesi chiusi) tengono la misura che avevano.
 */
function measureDescriptions(): void {
  const clipped = new Set(clippedDescriptions.value)
  let changed = false
  for (const text of diaryPage.value?.querySelectorAll<HTMLElement>('[data-desc-text]') ?? []) {
    const id = Number(text.dataset.descText)
    const over = text.classList.contains('open')
      ? text.clientHeight > parseFloat(getComputedStyle(text).lineHeight) * 1.5
      : text.scrollWidth > text.clientWidth
    if (over === clipped.has(id)) continue
    if (over) clipped.add(id)
    else clipped.delete(id)
    changed = true
  }
  if (changed) clippedDescriptions.value = clipped
}

// Si rimisura dopo ogni disegno della pagina e quando cambia la sua larghezza (finestra, menu laterale); i cambi di sola
// altezza, come un mese che si apre, li copre già il disegno.
let pageWidth = 0
const resizeObserver = new ResizeObserver(([observed]) => {
  if (observed.contentRect.width === pageWidth) return
  pageWidth = observed.contentRect.width
  measureDescriptions()
})
onMounted(() => { if (diaryPage.value) resizeObserver.observe(diaryPage.value) })
onUpdated(measureDescriptions)
onBeforeUnmount(() => resizeObserver.disconnect())

// Cambiando progetti le descrizioni tornano tutte chiuse.
watch(() => selectedIds.value.join(','), () => { openDescriptions.value = new Set() })

// Le letture possono sovrapporsi (scelta cambiata, avviso dal vivo, voce salvata): vale solo l'ultima risposta.
let diaryRequest = 0
// Vero dopo un cambio di progetti o di filtro: alla risposta i mesi ripartono dalla regola di partenza.
let restartMonths = true

/** Legge il diario dei progetti scelti; i mesi già visti restano aperti o chiusi come sono, salvo dopo un cambio di scelta. */
async function loadDiary(): Promise<void> {
  const current = ++diaryRequest
  const ids = selectedIds.value
  if (ids.length === 0) {
    diary.value = null
    return
  }
  try {
    const loaded = await api.diary(ids, status.value === 'ALL' ? null : status.value)
    if (current !== diaryRequest) return
    if (restartMonths) {
      openMonths.value = new Map()
      restartMonths = false
    }
    loaded.months.forEach((month, index) => {
      if (!openMonths.value.has(month.month)) openMonths.value.set(month.month, startsOpen(month, index))
    })
    diary.value = loaded
  } catch (failure) {
    if (current === diaryRequest) reportFailure(failure)
  }
}

// Clienti e progetti, archiviati compresi: la storia dei progetti chiusi è un uso tipico di questa pagina.
async function loadCatalog(): Promise<void> {
  try {
    const [loadedClients, loadedProjects] = await Promise.all([api.clients(true), api.projects(true)])
    clients.value = loadedClients
    projects.value = loadedProjects
  } catch (failure) {
    reportFailure(failure)
  }
}

watch(() => `${selectedIds.value.join(',')}|${status.value}`, () => {
  restartMonths = true
  void loadDiary()
})

onMounted(loadCatalog)
useLiveReload(() => {
  void loadCatalog()
  void loadDiary()
})

/** Progetto di una voce, come lo dà il diario (colore e modo di fatturare calcolati dal servizio). */
const projectOf = (line: DiaryEntry) => diary.value?.projects.find((project) => project.id === line.entry.projectId)
const titleOf = (project: Project | undefined) => (project ? project.fullName || project.name : '')
const isFixed = (line: DiaryEntry) => projectOf(line)?.billingType === 'FIXED'

const rowClass: Record<DiaryStatus, string> = { TO_INVOICE: 'diary-row-todo', INVOICED: 'diary-row-invoiced', NOT_BILLABLE: 'diary-row-unbillable' }

// Giorno della settimana breve nella lingua attiva: il formattatore si rifà a ogni cambio di lingua.
const weekday = computed(() => new Intl.DateTimeFormat(intlLocale(), { timeZone: 'UTC', weekday: 'short' }))

/** Giorno della settimana breve di una voce, per esempio «lun». */
const weekdayOf = (line: DiaryEntry) => weekday.value.format(new Date(`${line.entry.start.slice(0, 10)}T00:00:00Z`))
const dayOf = (line: DiaryEntry) => Number(line.entry.start.slice(8, 10))
/** Orario della voce, per esempio «15:00–18:00». */
const timeOf = (line: DiaryEntry) => `${line.entry.start.slice(11, 16)}–${line.entry.end?.slice(11, 16) ?? ''}`
/** Nome del mese AAAA-MM, per esempio «novembre 2026». */
const monthTitle = (month: string) => formatMonthYear(`${month}-01`)
const countLabel = (count: number) => t('diary.entries', count)
/** Larghezza di una quota nella barretta del mese. */
const share = (totals: DiaryTotals, seconds: number) => `${totals.seconds > 0 ? (seconds / totals.seconds) * 100 : 0}%`
/** Vero se fra le ore da fatturare ce ne sono a ore, quindi un importo da mostrare. */
const hasAmount = (totals: DiaryTotals) => totals.toInvoiceSeconds > totals.toInvoiceFixedSeconds
/** Parte a forfait delle ore da fatturare, che resta fuori dall'importo: vuota se non c'è. */
function fixedNote(totals: DiaryTotals): string {
  if (totals.toInvoiceFixedSeconds === 0) return ''
  return totals.toInvoiceFixedSeconds === totals.toInvoiceSeconds
    ? t('diary.fixedAll')
    : t('diary.fixedPart', { hours: formatDuration(totals.toInvoiceFixedSeconds) })
}

/** «ultima voce ieri · prima voce il 15 set 2026», dalle date date dal servizio. */
const whenLabel = computed(() => {
  const { firstDate, lastDate } = diary.value ?? {}
  if (!firstDate || !lastDate) return ''
  return t('diary.when', { age: ageLabel(daysBetween(lastDate, today())), date: `${formatShortDay(firstDate)} ${firstDate.slice(0, 4)}` })
})

// Finestra della voce, la stessa del calendario, con progetti attivi, attività ed etichette letti all'apertura.
const entryDialog = ref<DialogRequest | null>(null)
const dialogProjects = ref<Project[]>([])
const dialogTasks = ref<ProjectTask[]>([])
const dialogTags = ref<Tag[]>([])

/** Apre la finestra della voce, con le tendine aggiornate; una voce fatturata vi resta bloccata come ovunque. */
async function openEntry(line: DiaryEntry): Promise<void> {
  try {
    const [active, tasks, tags] = await Promise.all([api.projects(false), api.tasks(), api.tags()])
    dialogProjects.value = active
    dialogTasks.value = tasks
    dialogTags.value = tags
    entryDialog.value = { kind: 'edit', entry: line.entry }
  } catch (failure) {
    reportFailure(failure)
  }
}

/** Dopo un salvataggio o una cancellazione il diario si rilegge subito, con i mesi come sono. */
async function entrySaved(): Promise<void> {
  entryDialog.value = null
  await loadDiary()
}
</script>

<template>
  <header class="toolbar">
    <MenuButton />
    <div class="toolbar-nav">
      <h1 class="toolbar-title">{{ t('diary.title') }}</h1>
    </div>
  </header>

  <main ref="diaryPage" class="billing diary">
    <section class="billing-filters" :aria-label="t('diary.choices')">
      <div class="field">
        <label for="diary-client">{{ t('diary.client') }}</label>
        <Select v-model="clientId" input-id="diary-client" :options="clientOptions" option-label="label" option-value="id" filter show-clear fluid :placeholder="t('diary.allClients')">
          <template #option="{ option }"><span>{{ option.label }}</span><PersonalIcon v-if="option.personal" /></template>
        </Select>
      </div>
      <div class="field">
        <label for="diary-project">{{ t('diary.project') }}</label>
        <!-- Senza cliente scelto i progetti stanno sotto il loro cliente; la ricerca guarda anche il nome del cliente. -->
        <Select
          v-model="projectId"
          input-id="diary-project"
          :options="clientId === null ? projectGroups : projectOptions"
          option-label="label"
          option-value="id"
          :option-group-label="clientId === null ? 'label' : undefined"
          option-group-children="items"
          :filter-fields="['label', 'client']"
          filter
          fluid
          :placeholder="t('diary.chooseProject')"
        >
          <template #optiongroup="{ option }"><span>{{ option.label }}</span><PersonalIcon v-if="option.personal" /></template>
          <template #option="{ option }"><span>{{ option.label }}</span><PersonalIcon v-if="option.personal" /></template>
        </Select>
      </div>
      <div class="field">
        <span class="billing-label">{{ t('diary.show') }}</span>
        <SelectButton v-model="status" :options="statusOptions" option-label="label" option-value="value" :allow-empty="false" :aria-label="t('diary.show')" />
      </div>
      <div v-if="projectId !== null" class="billing-wide diary-extras">
        <span v-for="project in extraProjects" :key="project.id" class="diary-chip" :data-extra="project.name">
          <span class="swatch" :style="{ background: colorOrNeutral(project.effectiveColor) }" />{{ titleOf(project) }}
          <button type="button" class="diary-chip-remove" :aria-label="t('diary.remove', { name: project.name })" @click="removeExtra(project.id)">×</button>
        </span>
        <template v-if="extraOptions.length">
          <Select
            v-if="adding"
            :model-value="null"
            input-id="diary-extra"
            class="diary-extra-select"
            :options="extraOptions"
            option-label="label"
            option-value="id"
            filter
            :placeholder="t('diary.extraPlaceholder')"
            @update:model-value="addExtra"
          />
          <button v-else type="button" class="billing-quiet diary-link" data-add-project @click="adding = true">{{ t('diary.addProject') }}</button>
        </template>
        <span class="diary-spacer" />
        <label class="field-switch"><ToggleSwitch v-model="showNotes" input-id="diary-notes" /> {{ t('diary.notes') }}</label>
        <label class="field-switch"><ToggleSwitch v-model="allDescriptions" input-id="diary-descriptions" /> {{ t('diary.descriptions') }}</label>
        <button v-if="monthsAction" type="button" class="billing-quiet diary-link" data-months-action @click="monthsAction.run">{{ monthsAction.label }}</button>
      </div>
    </section>

    <p v-if="projectId === null" class="diary-invite" data-diary-invite>{{ t('diary.invite') }}</p>

    <template v-else-if="diary">
      <div v-if="diary.totals.entries > 0" class="diary-totals" data-diary-totals>
        <span><span class="muted">{{ t('diary.total') }}</span><strong data-total>{{ formatDuration(diary.totals.seconds) }}</strong></span>
        <span class="diary-gold">
          <span class="muted">{{ t('diary.toInvoice') }}</span><strong data-to-invoice>{{ formatDuration(diary.totals.toInvoiceSeconds) }}</strong>
          <span v-if="hasAmount(diary.totals)" data-to-invoice-amount>{{ formatAmount(diary.totals.toInvoiceAmount) }}</span>
          <span v-if="fixedNote(diary.totals)" class="diary-fixed" data-fixed-note>
            <span class="billable-mark fixed-mark" aria-hidden="true"><svg viewBox="0 0 12 12"><path d="M6 1 11 3.5v5L6 11 1 8.5v-5zM1 3.5 6 6l5-2.5M6 6v5" /></svg></span>{{ fixedNote(diary.totals) }}
          </span>
        </span>
        <span><span class="muted">{{ t('diary.invoiced') }}</span><strong data-invoiced>{{ formatDuration(diary.totals.invoicedSeconds) }}</strong></span>
        <span v-if="diary.totals.notBillableSeconds > 0">
          <span class="muted">{{ t('diary.notBillable') }}</span><strong data-not-billable>{{ formatDuration(diary.totals.notBillableSeconds) }}</strong>
        </span>
        <span class="diary-when" data-when>{{ whenLabel }}</span>
      </div>

      <p v-if="diary.months.length === 0" class="diary-invite" data-diary-empty>
        {{ status === 'ALL' ? t('diary.emptyAll') : t('diary.emptyFilter') }}
      </p>

      <section v-for="month in diary.months" :key="month.month" class="diary-month" :class="{ open: isOpen(month.month) }" :data-month="month.month">
        <h2 class="diary-month-head">
          <button type="button" :aria-expanded="isOpen(month.month)" @click="toggleMonth(month.month)">
            <span class="diary-caret" aria-hidden="true">{{ isOpen(month.month) ? '▾' : '▸' }}</span>
            <span class="diary-month-name">{{ monthTitle(month.month) }}<small>{{ countLabel(month.totals.entries) }}</small></span>
            <span class="diary-month-hours" data-month-hours>{{ formatDuration(month.totals.seconds) }}</span>
            <span class="diary-month-sub">
              <span class="diary-split" aria-hidden="true">
                <i class="todo" :style="{ width: share(month.totals, month.totals.toInvoiceSeconds) }" />
                <i class="invoiced" :style="{ width: share(month.totals, month.totals.invoicedSeconds) }" />
                <i class="unbillable" :style="{ width: share(month.totals, month.totals.notBillableSeconds) }" />
              </span>
              <span v-if="month.totals.toInvoiceSeconds > 0" class="diary-gold" data-month-to-invoice>
                {{ t('diary.monthToInvoice', { hours: formatDuration(month.totals.toInvoiceSeconds) }) }}<template v-if="hasAmount(month.totals)"> · {{ formatAmount(month.totals.toInvoiceAmount) }}</template><template v-if="fixedNote(month.totals)"> · {{ fixedNote(month.totals) }}</template>
              </span>
              <span v-if="month.totals.invoicedSeconds > 0">{{ t('diary.monthInvoiced', { hours: formatDuration(month.totals.invoicedSeconds) }) }}</span>
              <span v-if="month.totals.notBillableSeconds > 0">{{ t('diary.monthNotBillable', { hours: formatDuration(month.totals.notBillableSeconds) }) }}</span>
            </span>
          </button>
        </h2>
        <ol v-if="isOpen(month.month)" class="diary-entries">
          <li v-for="line in month.entries" :key="line.entry.id">
            <!--
              La riga non è un pulsante perché contiene la freccetta della descrizione, un pulsante a sé: il clic su tutta la
              riga apre la voce, da tastiera la apre il pulsante del giorno (il suo clic risale alla riga).
            -->
            <div class="diary-row" :class="rowClass[line.status]" :data-entry="line.entry.id" :data-status="line.status" :title="t('diary.openEntry')" @click="openEntry(line)">
              <button
                type="button"
                class="diary-day diary-open"
                :aria-label="t('diary.openEntryOf', { day: dayOf(line), month: monthTitle(month.month), time: timeOf(line) })"
              >
                <span>{{ weekdayOf(line) }}</span><b>{{ dayOf(line) }}</b>
              </button>
              <span class="diary-time">{{ timeOf(line) }}</span>
              <span class="diary-desc">
                <span v-if="multi" class="diary-project" data-entry-project>
                  <span class="swatch" :style="{ background: colorOrNeutral(projectOf(line)?.effectiveColor) }" />{{ titleOf(projectOf(line)) }}
                </span>
                <span class="diary-summary">
                  <span class="diary-text" :class="{ muted: !descriptionOf(line), open: isDescriptionOpen(line) }" :data-desc-text="line.entry.id">{{ descriptionOf(line) ? shownDescription(line) : t('diary.noDescription') }}</span>
                  <button
                    v-if="hasMore(line)"
                    type="button"
                    class="diary-more"
                    :aria-expanded="isDescriptionOpen(line)"
                    :aria-label="isDescriptionOpen(line) ? t('diary.closeDescription') : t('diary.openDescription')"
                    data-desc-toggle
                    @click.stop="toggleDescription(line)"
                  >
                    <span class="diary-caret" aria-hidden="true">{{ isDescriptionOpen(line) ? '▾' : '▸' }}</span>
                  </button>
                </span>
                <span v-for="tag in line.entry.tags" :key="tag.id" class="billing-tags">{{ tag.name }}</span>
                <span v-if="showNotes && line.entry.internalNote" class="diary-note" data-note>{{ line.entry.internalNote }}</span>
              </span>
              <span class="diary-hours">{{ formatDuration(line.entry.durationSeconds) }}</span>
              <span class="diary-state">
                <template v-if="line.status === 'INVOICED'">
                  <span class="invoiced-mark" aria-hidden="true">
                    <svg class="entry-lock" viewBox="0 0 12 14"><path d="M3 6V4a3 3 0 0 1 6 0v2h1.5v7h-9V6zm1.5 0h3V4a1.5 1.5 0 0 0-3 0z" fill="currentColor" /></svg>
                  </span>
                  <span>
                    {{ t('diary.invoicedOn', { date: formatShortDay(line.entry.invoicedOn ?? '') }) }}<template v-if="line.entry.invoiceReference"><br>{{ t('diary.invoiceReference', { reference: line.entry.invoiceReference }) }}</template>
                  </span>
                </template>
                <template v-else-if="line.status === 'TO_INVOICE'">
                  <span v-if="isFixed(line)" class="billable-mark fixed-mark" aria-hidden="true"><svg viewBox="0 0 12 12"><path d="M6 1 11 3.5v5L6 11 1 8.5v-5zM1 3.5 6 6l5-2.5M6 6v5" /></svg></span>
                  <span v-else class="billable-mark" aria-hidden="true">€</span>
                  <span class="diary-state-todo">{{ isFixed(line) ? t('diary.stateToInvoiceFixed') : t('diary.stateToInvoice') }}</span>
                </template>
                <template v-else>
                  <span class="unbillable-mark" aria-hidden="true">–</span>
                  <span>{{ t('diary.stateNotBillable') }}</span>
                </template>
              </span>
            </div>
          </li>
        </ol>
      </section>
    </template>
  </main>

  <EntryDialog
    :request="entryDialog"
    :projects="dialogProjects"
    :tasks="dialogTasks"
    :tags="dialogTags"
    @close="entryDialog = null"
    @saved="entrySaved"
    @failure="reportFailure"
  />
</template>
