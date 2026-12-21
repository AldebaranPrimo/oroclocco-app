<!--
  Pagina «Progetti»: colpo d'occhio sull'avanzamento di tutti i progetti non archiviati, di lavoro e personali (la casetta
  segna quelli di un cliente personale): fase, ultima attività, ore delle ultime otto settimane, riga di stato e prossimo
  passo. Tre viste sugli stessi dati (Settimane, Elenco, Fasi),
  scelte con un selettore a tre segmenti nella riga dei filtri; l'ultima vista si ricorda nel browser. Nella stessa riga
  il filtro per fatturazione (tutti, a ore, a forfait, non fatturabili), applicato dal servizio, e la legenda. Il
  riepilogo, minimo, sta nella barra in alto.
  Tutti i numeri li dà il servizio (GET /api/project-overview): per progetto le ore macchina e le ore uomo, due serie mai
  sommate, e i totali per settimana; i colori di progetti e clienti vengono dall'elenco dei progetti (GET /api/projects).
  Il clic su un progetto apre la banda di dettaglio a destra (ProjectBand.vue), che resta aperta cambiando progetto e si
  chiude con Esc; da 1024 pixel la pagina si stringe per farle posto, sotto i 600 occupa tutta la larghezza.
  La pagina si rilegge da sola quando i dati cambiano da un'altra strada (useLiveReload): vista, filtro, banda aperta e
  ciò che vi si sta scrivendo restano come sono. Ogni funzione ha lo strumento MCP equivalente (get_project_overview,
  update_project, derive_project). Testi nei file delle lingue, area «overview».
-->
<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { I18nT, useI18n } from 'vue-i18n'
import SelectButton from 'openvue/selectbutton'
import { api, type Client, type Project, type ProjectOverview } from '../api'
import { useLiveReload } from '../live'
import { BILLING_FILTERS, formatHours, overviewItems, readView, saveView, STALE_DAYS, type BillingFilter, type OverviewView } from '../overview'
import { useFailureToast } from '../shared'
import MenuButton from './MenuButton.vue'
import OverviewList from './OverviewList.vue'
import OverviewPhases from './OverviewPhases.vue'
import OverviewWeeks from './OverviewWeeks.vue'
import ProjectBand from './ProjectBand.vue'

const reportFailure = useFailureToast()
const { t } = useI18n()

const viewOptions = computed<{ value: OverviewView; label: string; title: string }[]>(() => (['weeks', 'list', 'phases'] as const)
  .map((value) => ({ value, label: t(`overview.views.${value}`), title: t(`overview.views.${value}Title`) })))
/** Scelte del filtro per fatturazione, ricalcolate a un cambio di lingua. */
const billingOptions = computed(() => BILLING_FILTERS.map(({ value, label }) => ({ value, label })))

const view = ref<OverviewView>(readView())
watch(view, saveView)
const billing = ref<BillingFilter>('ALL')
const overview = ref<ProjectOverview | null>(null)
const projects = ref<Project[]>([])
const clients = ref<Client[]>([])
const selectedId = ref<number | null>(null)

const items = computed(() => (overview.value ? overviewItems(overview.value, projects.value) : []))
const selected = computed(() => items.value.find((item) => item.line.id === selectedId.value) ?? null)
const staleCount = computed(() => items.value.filter((item) => item.stale).length)
const sum = (values: number[]) => values.reduce((total, value) => total + value, 0)

// Le riletture possono sovrapporsi (cambio di filtro, salvataggio, avviso del servizio): vale solo l'ultima risposta.
let loadRequest = 0
async function load(): Promise<void> {
  const current = ++loadRequest
  try {
    const [loaded, loadedProjects, loadedClients] = await Promise.all([
      api.projectOverview(billing.value === 'ALL' ? null : billing.value), api.projects(), api.clients(true),
    ])
    if (current !== loadRequest) return
    overview.value = loaded
    projects.value = loadedProjects
    clients.value = loadedClients
    // Un progetto uscito dalla panoramica (archiviato, o fuori dal filtro) non ha più nulla da mostrare nella banda.
    if (selectedId.value !== null && !loaded.projects.some((line) => line.id === selectedId.value)) selectedId.value = null
  } catch (failure) {
    if (current === loadRequest) reportFailure(failure)
  }
}

watch(billing, load)
onMounted(load)
useLiveReload(() => void load())

/** Apre la banda sul progetto scelto, o la aggiorna, e lo porta in vista se la pagina, stringendosi, l'ha spostato. */
async function select(id: number): Promise<void> {
  selectedId.value = id
  await nextTick()
  const name = items.value.find((item) => item.line.id === id)?.line.name
  const element = name ? document.querySelector(`[data-overview-project="${CSS.escape(name)}"]`) : null
  const box = element?.getBoundingClientRect()
  if (box && (box.top < 64 || box.bottom > window.innerHeight - 8)) element!.scrollIntoView({ block: 'center' })
}

const close = () => { selectedId.value = null }

/** Dopo una derivazione la banda passa al progetto nuovo, appena la panoramica lo contiene. */
async function openDerived(id: number): Promise<void> {
  await load()
  await select(id)
}

// Esc chiude la banda quando il fuoco è fuori da lei; dentro la banda lo intercetta ProjectBand, perché le tendine di
// OpenVue lo fermano anche da chiuse. Una tendina aperta lo usa per chiudersi e lo segna come usato: la banda resta.
function onKeydown(event: KeyboardEvent): void {
  if (event.key === 'Escape' && !event.defaultPrevented && selectedId.value !== null) close()
}
onMounted(() => document.addEventListener('keydown', onKeydown))
onBeforeUnmount(() => document.removeEventListener('keydown', onKeydown))
</script>

<template>
  <div class="overview-page" :class="{ 'overview-page-band': selected !== null }">
    <header class="toolbar">
      <MenuButton />
      <div class="toolbar-nav">
        <h1 class="toolbar-title">{{ t('menu.pages.overview') }}</h1>
      </div>
      <div class="toolbar-tools">
        <p v-if="overview" class="toolbar-total overview-summary" data-overview-summary>
          <span data-overview-count>{{ t('overview.projectCount', items.length) }}</span>
          <span :class="{ 'overview-warn': staleCount > 0 }" :title="t('overview.staleTitle', { days: STALE_DAYS })">{{ t('overview.staleCount', { n: staleCount }) }}</span>
          <I18nT keypath="overview.summaryHours" tag="span" scope="global">
            <template #machine><b data-overview-machine>{{ formatHours(sum(overview.machineTotalHours)) }}</b></template>
            <template #human><b data-overview-human>{{ formatHours(sum(overview.humanTotalHours)) }}</b></template>
          </I18nT>
        </p>
      </div>
    </header>

    <main class="overview">
      <section class="overview-filters" :aria-label="t('overview.filtersLabel')" data-overview-filters>
        <SelectButton v-model="view" :options="viewOptions" option-label="label" option-value="value" :allow-empty="false" size="small" :aria-label="t('overview.viewLabel')" data-overview-views>
          <template #option="{ option }">
            <span class="overview-view" :title="option.title">
              <svg v-if="option.value === 'weeks'" viewBox="0 0 14 14" aria-hidden="true"><path d="M1 2h3v3H1zM5.5 2h3v3h-3zM10 2h3v3h-3zM1 6.5h3v3H1zM5.5 6.5h3v3h-3zM10 6.5h3v3h-3zM1 11h3v2H1zM5.5 11h3v2h-3zM10 11h3v2h-3z" fill="currentColor" /></svg>
              <svg v-else-if="option.value === 'list'" viewBox="0 0 14 14" aria-hidden="true"><path d="M1 2.5h12M1 7h12M1 11.5h12" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" /></svg>
              <svg v-else viewBox="0 0 14 14" aria-hidden="true"><path d="M1 1h3.2v12H1zM5.4 1h3.2v8H5.4zM9.8 1H13v5H9.8z" fill="currentColor" /></svg>
              {{ option.label }}
            </span>
          </template>
        </SelectButton>
        <SelectButton v-model="billing" :options="billingOptions" option-label="label" option-value="value" :allow-empty="false" size="small" :aria-label="t('overview.billingLabel')" data-overview-billing />
        <p class="overview-legend" data-overview-legend>
          <template v-if="view === 'weeks'">
            <span class="overview-legend-scale" :title="t('overview.legendHoursTitle')">
              {{ t('overview.legendHours') }}
              <span class="overview-legend-steps"><i v-for="level in 5" :key="level" class="weeks-cell" :class="`level-${level}`" /></span>
            </span>
            <span class="overview-legend-scale" :title="t('overview.legendAgeTitle')">
              {{ t('overview.legendRecent') }}
              <span class="overview-legend-steps"><i v-for="step in 5" :key="step" class="weeks-cell level-4 overview-age-sample" :data-fade="step - 1" /></span>
              {{ t('overview.legendStale') }}
            </span>
          </template>
          <span v-else :title="t('overview.legendBarsTitle')">{{ t('overview.legendBars') }}</span>
          <span class="overview-warn-dot" :title="t('overview.legendStaleDotTitle', { days: STALE_DAYS })">{{ t('overview.legendStaleDot', { days: STALE_DAYS }) }}</span>
        </p>
      </section>

      <template v-if="overview">
        <OverviewWeeks
          v-if="view === 'weeks'"
          :items="items"
          :weeks="overview.weeks"
          :machine-totals="overview.machineTotalHours"
          :human-totals="overview.humanTotalHours"
          :selected-id="selectedId"
          @select="select"
        />
        <OverviewList v-else-if="view === 'list'" :items="items" :weeks="overview.weeks" :selected-id="selectedId" @select="select" />
        <OverviewPhases v-else :items="items" :weeks="overview.weeks" :selected-id="selectedId" @select="select" />
      </template>
    </main>

    <ProjectBand
      v-if="selected && overview"
      :item="selected"
      :weeks="overview.weeks"
      :today="overview.today"
      :clients="clients"
      @close="close"
      @saved="load"
      @derived="openDerived"
    />
  </div>
</template>
