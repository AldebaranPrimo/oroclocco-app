<!--
  Pagina «Esportazione»: si sceglie cosa esportare (periodo, cliente, progetti, ore fatturabili, stato di fatturazione),
  si vede il conteggio per cliente e progetto con una riga per voce come nel file, e si includono o escludono i
  progetti con una spunta. Si restringe anche per etichette (basta una di quelle scelte) e per testo nella descrizione,
  così la pagina fa da ricerca delle ore. L'interruttore «Etichette nel file» aggiunge al file la colonna delle etichette, che l'anteprima
  mostra accanto alle descrizioni. Le tendine di cliente e progetti propongono solo ciò che ha voci con periodo, ore e stato
  scelti. Le voci vanno dalla più recente, come nel file, ciascuna con il suo giorno nella colonna «Data», anche quando
  più voci hanno la stessa descrizione. «Scarica Excel» dà il file e non cambia nulla; «Esporta per
  fattura…» chiede data e riferimento della fattura, segna come fatturate tutte e sole le voci del file e lo scarica: da lì
  le voci si ritrovano in «Ore fatturate». L'interruttore «Date nel file», accanto ai pulsanti e spento di norma, aggiunge
  la colonna «Data» a entrambi i file; l'anteprima la mostra sempre.
  «Copia riepilogo» mette negli appunti, come testo da incollare in una mail, periodo, ore e importi dei progetti spuntati;
  il browser lo permette solo sull'indirizzo https, e altrove il pulsante non compare.
  La tariffa è quella che vale per il progetto, segnata «cliente» se ereditata. Un progetto a forfait mostra la sua
  dicitura sotto il nome e nessun importo: il forfait è un'informazione e il servizio lo lascia fuori dai totali.
  I progetti dei clienti segnati «Cliente personale» hanno la casetta, nella tendina e nell'anteprima: per riconoscerli
  si leggono i clienti, perché l'anteprima non porta il segno.
  Anteprima e tendine si rileggono da sole quando i dati cambiano da un'altra strada: filtri, spunte e descrizioni aperte
  restano come sono, i progetti comparsi nel frattempo arrivano spuntati.
  Ciò che manca al progetto per un file completo si completa da qui: «+ manca la denominazione completa» sotto il nome e
  «+ da indicare» nella colonna della persona di riferimento aprono una finestrella con il solo campo mancante, e dopo il
  salvataggio la riga si rilegge subito. La tariffa mancante resta un avviso: sta sul cliente, nella pagina «Clienti».
  Le voci si correggono da qui senza tornare al calendario: un clic sulla descrizione apre la finestra della voce. Dopo
  il salvataggio anteprima e tendine si rileggono subito (una voce spostata su un altro progetto cambia riga).
  Sotto i filtri «Tabella | Grafico» sceglie la vista, una alla volta, sugli stessi dati; si parte dalla tabella. Il grafico
  (ExportChart) mostra le ore giorno per giorno, un blocco per voce: un clic apre la stessa finestra della voce, e con il
  mouse una voce si trascina su un altro giorno. Durante un trascinamento le riletture dal vivo aspettano la fine. Spunte e
  pulsanti in fondo valgono per entrambe le viste; il grafico mostra tutte le voci dei filtri, anche dei progetti esclusi.
  I testi stanno in locales/<lingua>/export.json e seguono la lingua scelta; i valori dei filtri mandati al servizio sono
  quelli inglesi del contratto (billable, uninvoiced, …), qualunque sia la lingua.
-->
<script setup lang="ts">
import { computed, onMounted, reactive, ref, watch } from 'vue'
import { I18nT, useI18n } from 'vue-i18n'
import Button from 'openvue/button'
import Dialog from 'openvue/dialog'
import InputText from 'openvue/inputtext'
import MultiSelect from 'openvue/multiselect'
import Select from 'openvue/select'
import SelectButton from 'openvue/selectbutton'
import ToggleSwitch from 'openvue/toggleswitch'
import { useToast } from 'openvue/usetoast'
import { api, type BillableFilter, type InvoicedFilter, type ExportClientGroup, type ExportFileRequest, type ExportFilter, type ExportLine, type ExportPreview, type ExportProjectPreview, type Project, type ProjectTask, type Tag } from '../api'
import { useLiveReload } from '../live'
import { clientLabel, colorOrNeutral, compareText, formatAmount, formatRate, fullLabel, useBusyAction, type Choice } from '../shared'
import { addDays, formatDuration, formatPeriod, formatShortWeekday, monthStart, periodRange, today, type PeriodKind } from '../time'
import EntryDialog, { type DialogRequest } from './EntryDialog.vue'
import ExportChart from './ExportChart.vue'
import MenuButton from './MenuButton.vue'
import PersonalIcon from './PersonalIcon.vue'

const { t } = useI18n()
const toast = useToast()
const { busy, perform, reportFailure } = useBusyAction()

// Scelte a pulsanti: le etichette si calcolano a ogni cambio di lingua, i valori restano quelli del servizio.
const PERIODS: Exclude<PeriodKind, 'last30'>[] = ['thisMonth', 'lastMonth', 'lastQuarter', 'thisYear', 'all', 'custom']
const periodOptions = computed(() => PERIODS.map((value) => ({ value, label: t(`export.periods.${value}`) })))
const viewOptions = computed(() => [{ label: t('export.viewTable'), value: 'table' }, { label: t('export.viewChart'), value: 'chart' }])
const BILLABLE: BillableFilter[] = ['billable', 'non_billable', 'all']
const billableOptions = computed(() => BILLABLE.map((value) => ({ label: t(`export.billable.${value}`), value })))
const INVOICED: InvoicedFilter[] = ['uninvoiced', 'invoiced', 'all']
const invoicedOptions = computed(() => INVOICED.map((value) => ({ label: t(`export.invoiced.${value}`), value })))

// Vista del risultato: la tabella dell'anteprima o il grafico dei giorni, sugli stessi dati.
const view = ref<'table' | 'chart'>('table')
const period = ref<PeriodKind>('lastMonth')
const customFrom = ref('')
const customTo = ref('')
const clientId = ref<number | null>(null)
const projectIds = ref<number[]>([])
const billable = ref<BillableFilter>('billable')
const invoiced = ref<InvoicedFilter>('uninvoiced')
const includeTags = ref(false)
// Colonna «Data» nel file: vale solo per i file, l'anteprima mostra comunque le date.
const includeDates = ref(false)
const tagIds = ref<number[]>([])
const text = ref('')
const tags = ref<Tag[]>([])

const available = ref<ExportClientGroup[]>([])
const preview = ref<ExportPreview | null>(null)
const checked = ref(new Set<number>())
const expanded = ref(new Set<number>())
// Id dei clienti segnati «Cliente personale», archiviati compresi: le ore vecchie restano esportabili.
const personalClients = ref(new Set<number>())

const isPersonal = (group: ExportClientGroup) => group.clientId !== null && personalClients.value.has(group.clientId)

const invoiceDialog = ref(false)
const invoiceForm = reactive({ date: '', reference: '' })

/** Estremi del periodo scelto, nel fuso dell'utente; null lascia aperto quel lato. */
const range = computed(() => periodRange(period.value, { from: customFrom.value, to: customTo.value }))

const rangeLabel = computed(() => formatPeriod(range.value))

/**
 * Filtro delle tendine: solo periodo, ore e stato. Cliente e progetti non restringono le proprie scelte, ed etichette e
 * testo nemmeno, perché un errore di battitura non tolga dalla selezione il cliente scelto.
 */
const choicesFilter = computed<ExportFilter>(() => ({ billable: billable.value, invoiced: invoiced.value, ...range.value }))

/** Clienti con qualcosa da esportare con periodo, ore e stato scelti; le voci senza cliente non hanno una scelta propria. */
const clientOptions = computed<Choice[]>(() => available.value
  .filter((group) => group.clientId !== null)
  .map((group) => ({ id: group.clientId!, label: fullLabel(group.clientName ?? '', group.clientFullName) })))

/** Progetti con qualcosa da esportare, limitati al cliente scelto; «Senza progetto» (id 0) in fondo. */
const projectOptions = computed<Choice[]>(() => available.value
  .filter((group) => clientId.value === null || group.clientId === clientId.value)
  .flatMap((group) => group.projects.map((project) => ({ id: project.projectId, label: fullLabel(project.name, project.fullName), personal: isPersonal(group) })))
  .sort((a, b) => Number(a.id === 0) - Number(b.id === 0) || compareText(a.label, b.label)))

const filter = computed<ExportFilter>(() => ({
  ...choicesFilter.value,
  clientId: clientId.value,
  projectIds: projectIds.value.length ? [...projectIds.value] : null,
  tagIds: tagIds.value.length ? [...tagIds.value] : null,
  text: text.value.trim() || null,
}))

/** Richiesta dell'anteprima e del file: i filtri più l'interruttore delle etichette, che le aggiunge alle righe senza cambiare le voci. */
const exportRequest = computed<ExportFilter>(() => ({ ...filter.value, includeTags: includeTags.value }))

const allProjects = computed(() => preview.value?.clients.flatMap((group) => group.projects) ?? [])
const selectedProjects = computed(() => allProjects.value.filter((project) => checked.value.has(project.projectId)))
const selectedSeconds = computed(() => selectedProjects.value.reduce((sum, project) => sum + project.seconds, 0))
const selectedAmount = computed(() => selectedProjects.value.reduce((sum, project) => sum + project.amount, 0))
const selectedHasFixed = computed(() => selectedProjects.value.some((project) => project.billingType === 'FIXED'))
const allChecked = computed(() => allProjects.value.every((project) => checked.value.has(project.projectId)))
const canInvoice = computed(() => invoiced.value === 'uninvoiced' && checked.value.size > 0)

/** Campo del progetto che si completa dall'anteprima; l'etichetta della finestrella viene da missingLabel. */
type MissingField = 'fullName' | 'contactPerson'
/** Etichetta del campo mancante nella lingua attiva, per titolo e campo della finestrella. */
const missingLabel = (field: MissingField) => t(`export.missing.${field}`)

// Finestrella per completare un campo mancante: progetto, campo e valore scritto.
const missingDialog = ref(false)
const missingForm = reactive({ projectId: 0, projectName: '', field: 'fullName' as MissingField, value: '' })

function askMissing(project: ExportProjectPreview, field: MissingField): void {
  Object.assign(missingForm, { projectId: project.projectId, projectName: project.name, field, value: '' })
  missingDialog.value = true
}

/**
 * Salva il solo campo mancante sul progetto e rilegge subito anteprima e tendine, senza aspettare l'avviso dal vivo:
 * spunte e descrizioni aperte restano come sono.
 */
async function saveMissing(): Promise<void> {
  const value = missingForm.value.trim()
  if (!value) return
  if (!(await perform(() => api.updateProject(missingForm.projectId, { [missingForm.field]: value })))) return
  missingDialog.value = false
  await Promise.all([loadPreview(true), loadChoices()])
}

let previewRequest = 0
/**
 * Rilegge l'anteprima. Ogni filtro cambiato la rilancia con tutti i progetti spuntati; con keepChecked (rilettura per
 * dati cambiati altrove) chi era escluso resta escluso e solo i progetti nuovi arrivano spuntati. Vale solo la risposta
 * all'ultima richiesta, quelle precedenti si scartano.
 */
async function loadPreview(keepChecked = false): Promise<void> {
  const current = ++previewRequest
  try {
    const loaded = await api.exportPreview(exportRequest.value)
    if (current !== previewRequest) return
    const shown = new Set(allProjects.value.map((project) => project.projectId))
    const ids = loaded.clients.flatMap((group) => group.projects.map((project) => project.projectId))
    preview.value = loaded
    checked.value = new Set(keepChecked ? ids.filter((id) => !shown.has(id) || checked.value.has(id)) : ids)
  } catch (failure) {
    if (current === previewRequest) reportFailure(failure)
  }
}

// Le scelte delle tendine vengono da una seconda anteprima, senza cliente né progetti; anche qui vale l'ultima risposta.
let choicesRequest = 0
async function loadChoices(): Promise<void> {
  const current = ++choicesRequest
  try {
    const loaded = await api.exportPreview(choicesFilter.value)
    if (current === choicesRequest) available.value = loaded.clients
  } catch (failure) {
    if (current === choicesRequest) reportFailure(failure)
  }
}

watch(filter, () => loadPreview())
// Le etichette non cambiano quali progetti ci sono: spunte e descrizioni aperte restano come sono.
watch(includeTags, () => loadPreview(true))
watch(choicesFilter, loadChoices)
// Un cliente o un progetto che non è più fra le scelte esce anche dalla selezione, per non filtrare su qualcosa di invisibile.
watch([clientOptions, projectOptions], () => {
  if (clientId.value !== null && !clientOptions.value.some((option) => option.id === clientId.value)) clientId.value = null
  const kept = projectIds.value.filter((id) => projectOptions.value.some((option) => option.id === id))
  if (kept.length !== projectIds.value.length) projectIds.value = kept
})

async function loadPersonalClients(): Promise<void> {
  try {
    const clients = await api.clients(true)
    personalClients.value = new Set(clients.filter((client) => client.personal).map((client) => client.id))
  } catch (failure) {
    reportFailure(failure)
  }
}

async function loadTags(): Promise<void> {
  try {
    tags.value = await api.tags()
  } catch (failure) {
    reportFailure(failure)
  }
}

onMounted(() => {
  void loadPreview()
  void loadChoices()
  void loadPersonalClients()
  void loadTags()
})

/*
  Interfaccia dal vivo. Durante un trascinamento nel grafico la rilettura aspetta la fine del gesto: altrimenti i blocchi
  cambierebbero sotto il puntatore.
*/
const chartDragging = ref(false)
let reloadWaiting = false

function reloadAll(): void {
  void loadPreview(true)
  void loadChoices()
  void loadPersonalClients()
  void loadTags()
}

useLiveReload(() => {
  if (chartDragging.value) reloadWaiting = true
  else reloadAll()
})

watch(chartDragging, (dragging) => {
  if (dragging || !reloadWaiting) return
  reloadWaiting = false
  reloadAll()
})

function choosePeriod(kind: PeriodKind): void {
  if (kind === 'custom' && period.value !== 'custom') {
    customFrom.value = range.value.from ?? ''
    customTo.value = range.value.to ?? ''
  }
  period.value = kind
}

function toggleProject(id: number): void {
  if (checked.value.has(id)) checked.value.delete(id)
  else checked.value.add(id)
}

/** Stato della spunta di un cliente: tutti, alcuni o nessuno dei suoi progetti inclusi. */
function groupState(group: ExportClientGroup): 'all' | 'some' | 'none' {
  const count = group.projects.filter((project) => checked.value.has(project.projectId)).length
  return count === group.projects.length ? 'all' : count > 0 ? 'some' : 'none'
}

function toggleClient(group: ExportClientGroup): void {
  const include = groupState(group) !== 'all'
  for (const project of group.projects) {
    if (include) checked.value.add(project.projectId)
    else checked.value.delete(project.projectId)
  }
}

function toggleLines(id: number): void {
  if (expanded.value.has(id)) expanded.value.delete(id)
  else expanded.value.add(id)
}

/** Giorno della voce della riga, per esempio «lun 30 nov». */
const lineDay = (line: ExportLine) => formatShortWeekday(line.start.slice(0, 10))

// Finestra della voce, la stessa del calendario, con progetti attivi, attività ed etichette letti all'apertura.
const entryDialog = ref<DialogRequest | null>(null)
const dialogProjects = ref<Project[]>([])
const dialogTasks = ref<ProjectTask[]>([])

/**
 * Apre la finestra della voce: la voce intera si legge fra quelle del suo giorno, insieme ai progetti e alle attività
 * proposti nelle tendine. Se nel frattempo la voce è sparita, l'anteprima si rilegge.
 */
async function openEntry(line: ExportLine): Promise<void> {
  const day = line.start.slice(0, 10)
  try {
    const [entries, projects, tasks] = await Promise.all([api.entries(day, day), api.projects(false), api.tasks()])
    const entry = entries.find((candidate) => candidate.id === line.id)
    if (!entry) {
      await loadPreview(true)
      return
    }
    dialogProjects.value = projects
    dialogTasks.value = tasks
    entryDialog.value = { kind: 'edit', entry }
  } catch (failure) {
    reportFailure(failure)
  }
}

/** Dopo un salvataggio o una cancellazione dalla finestra, anteprima e tendine si rileggono subito. */
async function entrySaved(): Promise<void> {
  entryDialog.value = null
  await Promise.all([loadPreview(true), loadChoices()])
}

/** Una voce spostata dal grafico, o riportata indietro: anteprima e tendine si rileggono subito, come dopo la finestra. */
async function chartChanged(): Promise<void> {
  await Promise.all([loadPreview(true), loadChoices()])
}

/**
 * Filtro per il file: se qualche progetto è escluso, i progetti spuntati prendono il posto di quelli del filtro.
 * Con explicit i progetti spuntati si indicano comunque, perché il file non dipenda da un filtro troppo largo.
 * Porta anche l'interruttore «Date nel file», che vale per entrambe le esportazioni.
 */
function fileFilter(explicit: boolean): ExportFileRequest {
  const request = explicit || !allChecked.value ? { ...exportRequest.value, projectIds: [...checked.value] } : exportRequest.value
  return { ...request, includeDates: includeDates.value }
}

const downloadPlain = () => perform(() => api.exportFile(fileFilter(false)))

// Gli appunti si scrivono solo in un contesto sicuro (https o la macchina stessa).
const canCopy = window.isSecureContext && navigator.clipboard !== undefined

/** Riepilogo in testo dei progetti spuntati, per cliente: ore e importo, o la dicitura del forfait, e il totale. */
function summaryText(): string {
  const lines = [t('export.summary.period', { range: rangeLabel.value })]
  for (const group of preview.value?.clients ?? []) {
    const projects = group.projects.filter((project) => checked.value.has(project.projectId))
    if (projects.length === 0) continue
    lines.push('', group.clientName === null ? clientLabel(null) : fullLabel(group.clientName, group.clientFullName))
    for (const project of projects) {
      const value = project.billingType === 'FIXED' ? ` (${project.fixedLabel})` : project.amount > 0 ? `, ${formatAmount(project.amount)}` : ''
      lines.push(t('export.summary.project', { project: fullLabel(project.name, project.fullName), hours: formatDuration(project.seconds), value }))
    }
  }
  const amount = selectedAmount.value > 0 ? `, ${formatAmount(selectedAmount.value)}` : ''
  const total = selectedHasFixed.value ? 'export.summary.totalFixedExcluded' : 'export.summary.total'
  lines.push('', t(total, { hours: formatDuration(selectedSeconds.value), amount }))
  return lines.join('\n')
}

async function copySummary(): Promise<void> {
  if (!(await perform(() => navigator.clipboard.writeText(summaryText())))) return
  toast.add({ severity: 'success', summary: t('export.summaryCopied'), detail: t('export.summaryCopiedDetail'), life: 4000 })
}

function openInvoice(): void {
  // La fattura si chiude all'ultimo giorno del mese delle ore, anche se il file si prepara nei giorni successivi.
  invoiceForm.date = addDays(monthStart(preview.value?.lastDate ?? today(), 1), -1)
  invoiceForm.reference = ''
  invoiceDialog.value = true
}

async function confirmInvoice(): Promise<void> {
  const reference = invoiceForm.reference.trim()
  const request = {
    ...fileFilter(clientId.value === null),
    forInvoice: true,
    invoicedOn: invoiceForm.date,
    ...(reference ? { invoiceReference: reference } : {}),
  }
  if (!(await perform(() => api.exportFile(request)))) return
  invoiceDialog.value = false
  toast.add({ severity: 'success', summary: t('export.invoiceDone'), detail: t('export.invoiceDoneDetail'), life: 7000 })
  await Promise.all([loadPreview(), loadChoices()])
}
</script>

<template>
  <header class="toolbar">
    <MenuButton />
    <div class="toolbar-nav">
      <h1 class="toolbar-title">{{ t('export.title') }}</h1>
    </div>
  </header>

  <main class="billing">
    <section class="billing-filters" :aria-label="t('export.filters')">
      <div class="field billing-wide">
        <span class="billing-label">{{ t('export.period') }}</span>
        <div class="billing-chips">
          <button
            v-for="option in periodOptions"
            :key="option.value"
            type="button"
            class="billing-chip"
            :class="{ on: period === option.value }"
            :aria-pressed="period === option.value"
            @click="choosePeriod(option.value)"
          >{{ option.label }}</button>
          <template v-if="period === 'custom'">
            <InputText id="billing-from" v-model="customFrom" type="date" size="small" :aria-label="t('export.fromDay')" />
            <InputText id="billing-to" v-model="customTo" type="date" size="small" :aria-label="t('export.toDay')" />
          </template>
          <span v-else class="billing-range" data-range>{{ rangeLabel }}</span>
        </div>
      </div>
      <div class="field">
        <label for="billing-client">{{ t('export.client') }}</label>
        <Select v-model="clientId" input-id="billing-client" :options="clientOptions" option-label="label" option-value="id" filter show-clear fluid :placeholder="t('export.allClients')" />
      </div>
      <div class="field">
        <label for="billing-projects">{{ t('export.projects') }}</label>
        <MultiSelect
          v-model="projectIds"
          input-id="billing-projects"
          :options="projectOptions"
          option-label="label"
          option-value="id"
          filter
          fluid
          :max-selected-labels="2"
          :selected-items-label="t('export.selectedProjects', ['{0}'])"
          :placeholder="t('export.allProjects', { count: projectOptions.length })"
        >
          <template #option="{ option }"><span>{{ option.label }}</span><PersonalIcon v-if="option.personal" /></template>
        </MultiSelect>
      </div>
      <div class="field">
        <span class="billing-label">{{ t('export.hours') }}</span>
        <SelectButton v-model="billable" :options="billableOptions" option-label="label" option-value="value" :allow-empty="false" :aria-label="t('export.hours')" />
      </div>
      <div class="field">
        <span class="billing-label">{{ t('export.status') }}</span>
        <SelectButton v-model="invoiced" :options="invoicedOptions" option-label="label" option-value="value" :allow-empty="false" :aria-label="t('export.status')" />
      </div>
      <div class="field">
        <label for="billing-tag-filter">{{ t('export.tags') }}</label>
        <MultiSelect
          v-model="tagIds"
          input-id="billing-tag-filter"
          :options="tags"
          option-label="name"
          option-value="id"
          filter
          fluid
          :max-selected-labels="3"
          :selected-items-label="t('export.selectedTags', ['{0}'])"
          :placeholder="t('export.allTags')"
        />
      </div>
      <div class="field">
        <label for="billing-text">{{ t('export.text') }}</label>
        <InputText id="billing-text" v-model="text" type="search" fluid :placeholder="t('export.search')" />
      </div>
      <div class="field">
        <span class="billing-label">{{ t('export.file') }}</span>
        <label class="field-switch"><ToggleSwitch v-model="includeTags" input-id="billing-tags" /> {{ t('export.tagsInFile') }}</label>
      </div>
    </section>

    <div class="billing-views">
      <SelectButton v-model="view" :options="viewOptions" option-label="label" option-value="value" :allow-empty="false" :aria-label="t('export.view')" data-export-views />
    </div>

    <section class="billing-result">
      <ExportChart
        v-if="view === 'chart' && preview"
        :preview="preview"
        :from="range.from"
        :to="range.to"
        @open="openEntry"
        @changed="chartChanged"
        @dragging="chartDragging = $event"
      />
      <div v-else-if="view === 'table'" class="catalog-scroll">
        <table class="catalog-table billing-table">
          <thead>
            <tr>
              <th class="billing-check" /><th>{{ t('export.columns.date') }}</th><th>{{ t('export.columns.project') }}</th><th>{{ t('export.columns.contact') }}</th>
              <th class="number">{{ t('export.columns.entries') }}</th><th class="number">{{ t('export.columns.hours') }}</th>
              <th class="number">{{ t('export.columns.rate') }}</th><th class="number">{{ t('export.columns.amount') }}</th>
            </tr>
          </thead>
          <tbody v-for="group in preview?.clients ?? []" :key="group.clientId ?? 0">
            <tr class="billing-client" :data-client="clientLabel(group.clientName)">
              <td>
                <input
                  type="checkbox"
                  :checked="groupState(group) === 'all'"
                  :indeterminate="groupState(group) === 'some'"
                  :aria-label="t('export.include', { name: clientLabel(group.clientName) })"
                  @change="toggleClient(group)"
                />
              </td>
              <td colspan="4">
                <template v-if="group.clientFullName">{{ group.clientFullName }} <span class="muted">{{ group.clientName }}</span></template>
                <template v-else>{{ clientLabel(group.clientName) }}</template>
              </td>
              <td class="number">{{ formatDuration(group.seconds) }}</td>
              <td />
              <td class="number">{{ formatAmount(group.amount) }}</td>
            </tr>
            <template v-for="project in group.projects" :key="project.projectId">
              <tr :class="{ excluded: !checked.has(project.projectId) }" :data-project="project.name">
                <td>
                  <input type="checkbox" :checked="checked.has(project.projectId)" :aria-label="t('export.include', { name: project.name })" @change="toggleProject(project.projectId)" />
                </td>
                <td />
                <td class="billing-name">
                  <span class="swatch" :style="{ background: colorOrNeutral(project.color) }" />
                  <template v-if="project.fullName"><b>{{ project.fullName }}</b> <span class="muted">{{ project.name }}</span></template>
                  <b v-else>{{ project.name }}</b>
                  <PersonalIcon v-if="isPersonal(group)" />
                  <button
                    v-if="project.lines.length"
                    type="button"
                    class="billing-toggle"
                    :aria-expanded="expanded.has(project.projectId)"
                    :aria-label="t('export.descriptionsOf', { name: project.name })"
                    @click="toggleLines(project.projectId)"
                  >{{ expanded.has(project.projectId) ? '▾' : '▸' }}</button>
                  <!-- Lo spazio sta nell'espressione: uno spazio da solo in testa all'elemento il compilatore lo toglierebbe. -->
                  <span v-if="!checked.has(project.projectId)" class="muted">{{ ' ' + t('export.excluded') }}</span>
                  <span v-if="project.billingType === 'FIXED'" class="billing-sub muted" data-fixed-label>{{ project.fixedLabel }}</span>
                  <button v-if="project.missingFullName" type="button" class="billing-warn billing-add" data-add-full-name @click="askMissing(project, 'fullName')">
                    <span class="billing-add-plus" aria-hidden="true">+</span> {{ t('export.missingFullName') }}
                  </button>
                  <span v-if="project.missingRate" class="billing-warn">{{ t('export.missingRate') }}</span>
                </td>
                <td>
                  <span v-if="project.contactPerson">{{ project.contactPerson }}</span>
                  <button v-else-if="project.missingContactPerson" type="button" class="billing-add" data-add-contact :aria-label="t('export.addContact', { name: project.name })" @click="askMissing(project, 'contactPerson')">
                    <span class="billing-add-plus" aria-hidden="true">+</span> {{ t('export.toIndicate') }}
                  </button>
                </td>
                <td class="number">{{ project.entries }}</td>
                <td class="number">{{ formatDuration(project.seconds) }}</td>
                <td class="number" data-rate>
                  <template v-if="project.billingType === 'FIXED'">{{ t('common.fixed.plain') }}</template>
                  <template v-else>{{ formatRate(project.hourlyRateCents) }}<span v-if="project.rateInherited" class="muted">{{ ' ' + t('export.rateInherited') }}</span></template>
                </td>
                <td class="number" data-amount>{{ project.billingType === 'FIXED' ? '—' : formatAmount(project.amount) }}</td>
              </tr>
              <template v-if="expanded.has(project.projectId)">
                <tr v-for="line in project.lines" :key="line.id" class="billing-line" :class="{ excluded: !checked.has(project.projectId) }">
                  <td />
                  <td data-line-date>{{ lineDay(line) }}</td>
                  <td class="billing-name">
                    <button type="button" class="billing-open" :data-open-line="line.id" :title="t('export.openEntry')" @click="openEntry(line)">{{ line.description || t('export.noDescription') }}</button>
                    <span v-if="line.tags" class="billing-tags" data-tags>{{ line.tags }}</span>
                  </td>
                  <td />
                  <td />
                  <td class="number">{{ formatDuration(line.seconds) }}</td>
                  <td />
                  <td class="number">{{ project.billingType === 'FIXED' ? '—' : formatAmount(line.amount) }}</td>
                </tr>
              </template>
            </template>
          </tbody>
          <tbody v-if="preview && allProjects.length === 0">
            <tr><td colspan="8" class="billing-empty">{{ t('export.empty') }}</td></tr>
          </tbody>
        </table>
      </div>
      <div class="billing-foot">
        <I18nT keypath="export.selectedTotal" tag="p" class="billing-total" scope="global">
          <template #hours><strong data-selected-hours>{{ formatDuration(selectedSeconds) }}</strong></template>
          <template #amount><strong data-selected-amount>{{ formatAmount(selectedAmount) }}</strong></template>
        </I18nT>
        <label class="field-switch"><ToggleSwitch v-model="includeDates" input-id="billing-dates" /> {{ t('export.datesInFile') }}</label>
        <Button v-if="canCopy" :label="t('export.copySummary')" severity="secondary" outlined :disabled="checked.size === 0 || busy" @click="copySummary" />
        <Button :label="t('export.downloadExcel')" severity="secondary" outlined :disabled="checked.size === 0 || busy" @click="downloadPlain" />
        <Button :label="t('export.exportForInvoice')" :disabled="!canInvoice || busy" @click="openInvoice" />
        <p v-if="selectedHasFixed" class="billing-note muted" data-fixed-note>{{ t('export.fixedNote') }}</p>
      </div>
    </section>
  </main>

  <Dialog :visible="invoiceDialog" modal :header="t('export.invoiceDialog.header')" class="entry-dialog" :draggable="false" @update:visible="invoiceDialog = false">
    <form id="invoice-form" class="dialog-form" @submit.prevent="confirmInvoice">
      <I18nT keypath="export.invoiceDialog.selected" tag="p" class="billing-summary" scope="global">
        <template #hours><strong>{{ formatDuration(selectedSeconds) }}</strong></template>
        <template #amount><strong>{{ formatAmount(selectedAmount) }}</strong></template>
      </I18nT>
      <div class="field">
        <label for="invoice-date">{{ t('export.invoiceDialog.date') }}</label><InputText id="invoice-date" v-model="invoiceForm.date" type="date" fluid required />
      </div>
      <div class="field">
        <label for="invoice-ref">{{ t('export.invoiceDialog.reference') }}</label>
        <InputText id="invoice-ref" v-model="invoiceForm.reference" fluid />
      </div>
      <p class="dialog-invoiced">{{ t('export.invoiceDialog.warning') }}</p>
    </form>
    <template #footer>
      <Button :label="t('common.cancel')" text severity="secondary" @click="invoiceDialog = false" />
      <Button type="submit" form="invoice-form" :label="t('export.invoiceDialog.confirm')" :loading="busy" />
    </template>
  </Dialog>

  <Dialog
    :visible="missingDialog"
    modal
    :header="t('export.missing.header', { field: missingLabel(missingForm.field), project: missingForm.projectName })"
    class="entry-dialog"
    :draggable="false"
    @update:visible="missingDialog = false"
  >
    <form id="missing-form" class="dialog-form" @submit.prevent="saveMissing">
      <div class="field">
        <label for="missing-value">{{ missingLabel(missingForm.field) }}</label>
        <InputText id="missing-value" v-model="missingForm.value" fluid autofocus required />
      </div>
    </form>
    <template #footer>
      <Button :label="t('common.cancel')" text severity="secondary" @click="missingDialog = false" />
      <Button type="submit" form="missing-form" :label="t('common.save')" :loading="busy" :disabled="!missingForm.value.trim()" />
    </template>
  </Dialog>

  <EntryDialog
    :request="entryDialog"
    :projects="dialogProjects"
    :tasks="dialogTasks"
    :tags="tags"
    @close="entryDialog = null"
    @saved="entrySaved"
    @failure="reportFailure"
  />
</template>
