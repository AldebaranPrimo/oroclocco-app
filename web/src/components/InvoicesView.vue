<!--
  Pagina «Ore fatturate»: i conteggi delle ore usati per le fatture, cioè le voci fatturate insieme (stessa data, stesso
  riferimento, stesso cliente), con ore e importo. I conteggi stanno sotto l'anno della data di fatturazione, dal più
  recente; ogni anno porta numero di conteggi, ore e importo, e si apre o si chiude: all'arrivo è aperto solo il più
  recente. Da qui si riscarica il file di un conteggio, si aggiunge o si corregge il riferimento e si annulla la
  fatturazione, dopo una finestra di conferma: le ore tornano da fatturare e si possono di nuovo modificare.
  L'elenco si rilegge da solo quando i dati cambiano da un'altra strada: gli anni aperti o chiusi restano come sono, un
  anno comparso nel frattempo arriva chiuso, salvo che sia il più recente; le finestre del riferimento e della conferma,
  se aperte, restano come sono.
  I testi stanno in locales/<lingua>/invoices.json e seguono la lingua scelta.
-->
<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import Button from 'openvue/button'
import Dialog from 'openvue/dialog'
import InputText from 'openvue/inputtext'
import { api, type InvoiceGroup } from '../api'
import { useLiveReload } from '../live'
import { clientLabel, formatAmount, fullLabel, useBusyAction } from '../shared'
import { formatDate, formatDuration } from '../time'
import ClearInvoiceDialog from './ClearInvoiceDialog.vue'
import MenuButton from './MenuButton.vue'

/** Un anno di conteggi, con i totali dell'anno. */
interface InvoiceYear { year: string; groups: InvoiceGroup[]; seconds: number; amount: number }

const { t } = useI18n()
const { busy, perform, reportFailure } = useBusyAction()

const invoices = ref<InvoiceGroup[]>([])
const openYears = ref(new Set<string>())
const referenceEdit = ref<InvoiceGroup | null>(null)
const referenceText = ref('')
const clearing = ref<InvoiceGroup | null>(null)

// Anni già mostrati almeno una volta: solo per quelli nuovi si decide se arrivano aperti.
const seenYears = new Set<string>()

const invoiceKey = (group: InvoiceGroup) => `${group.invoicedOn}|${group.reference ?? ''}|${group.clientId ?? ''}`
const yearOf = (group: InvoiceGroup) => group.invoicedOn.slice(0, 4)
const countLabel = (count: number) => t('invoices.count', count)

/** Conteggi divisi per anno della data di fatturazione, dal più recente; dentro l'anno l'ordine resta quello del servizio. */
const years = computed<InvoiceYear[]>(() => {
  const byYear = new Map<string, InvoiceYear>()
  for (const group of invoices.value) {
    const year = yearOf(group)
    const section = byYear.get(year) ?? { year, groups: [], seconds: 0, amount: 0 }
    section.groups.push(group)
    section.seconds += group.seconds
    section.amount += group.amount
    byYear.set(year, section)
  }
  return [...byYear.values()].sort((a, b) => b.year.localeCompare(a.year))
})

/** Registra gli anni comparsi per la prima volta e apre il più recente fra tutti, se è uno di questi. */
function rememberYears(loaded: InvoiceGroup[]): void {
  const found = [...new Set(loaded.map(yearOf))].sort().reverse()
  for (const year of found) {
    if (seenYears.has(year)) continue
    seenYears.add(year)
    if (year === found[0]) openYears.value.add(year)
  }
}

function toggleYear(year: string): void {
  if (openYears.value.has(year)) openYears.value.delete(year)
  else openYears.value.add(year)
}

// Le riletture possono sovrapporsi (dopo un'azione e all'avviso del servizio): vale solo l'ultima risposta.
let loadRequest = 0
async function loadInvoices(): Promise<void> {
  const current = ++loadRequest
  try {
    const loaded = await api.invoices()
    if (current !== loadRequest) return
    rememberYears(loaded)
    invoices.value = loaded
  } catch (failure) {
    if (current === loadRequest) reportFailure(failure)
  }
}

onMounted(loadInvoices)
useLiveReload(loadInvoices)

const downloadInvoice = (group: InvoiceGroup) => perform(() => api.exportFile({
  // I progetti e non il cliente: una fattura senza cliente altrimenti prenderebbe anche le voci di altri clienti.
  projectIds: group.projectIds,
  billable: 'all',
  invoiced: 'invoiced',
  invoiceDate: group.invoicedOn,
  invoiceReferenceFilter: group.reference ?? '',
}))

function openReference(group: InvoiceGroup): void {
  referenceEdit.value = group
  referenceText.value = group.reference ?? ''
}

async function saveReference(): Promise<void> {
  const group = referenceEdit.value
  if (group === null) return
  if (!(await perform(() => api.setInvoiceReference(group.entryIds, referenceText.value.trim())))) return
  referenceEdit.value = null
  await loadInvoices()
}

/** Avviso della finestra di conferma: cosa contiene il conteggio e cosa succede annullandone la fatturazione. */
const clearMessage = computed(() => {
  const group = clearing.value
  if (group === null) return ''
  return t(group.reference ? 'invoices.clearMessageWithReference' : 'invoices.clearMessage', {
    entries: t('invoices.entries', group.entries),
    hours: formatDuration(group.seconds),
    amount: formatAmount(group.amount),
    date: formatDate(group.invoicedOn),
    reference: group.reference ?? '',
  })
})

/** Annulla la fatturazione del conteggio confermato; se non riesce la finestra resta aperta, con l'avviso dell'errore. */
async function clearGroup(): Promise<void> {
  const group = clearing.value
  if (group === null) return
  if (!(await perform(() => api.clearInvoice(group.entryIds)))) return
  clearing.value = null
  await loadInvoices()
}
</script>

<template>
  <header class="toolbar">
    <MenuButton />
    <div class="toolbar-nav">
      <h1 class="toolbar-title">{{ t('invoices.title') }}</h1>
    </div>
  </header>

  <main class="billing">
    <p class="billing-note muted">{{ t('invoices.intro') }}</p>
    <section class="billing-result">
      <div class="catalog-scroll">
        <table class="catalog-table billing-table">
          <thead>
            <tr>
              <th>{{ t('invoices.columns.date') }}</th><th>{{ t('invoices.columns.reference') }}</th><th>{{ t('invoices.columns.clientProjects') }}</th>
              <th class="number">{{ t('invoices.columns.hours') }}</th><th class="number">{{ t('invoices.columns.amount') }}</th><th />
            </tr>
          </thead>
          <tbody v-for="section in years" :key="section.year">
            <tr class="billing-client billing-year" :data-year="section.year">
              <td colspan="3">
                <button type="button" class="billing-toggle" :aria-expanded="openYears.has(section.year)" @click="toggleYear(section.year)">
                  <span aria-hidden="true">{{ openYears.has(section.year) ? '▾' : '▸' }}</span> {{ section.year }}
                </button>
                <span class="muted"> · {{ countLabel(section.groups.length) }}</span>
              </td>
              <td class="number">{{ formatDuration(section.seconds) }}</td>
              <td class="number">{{ formatAmount(section.amount) }}</td>
              <td />
            </tr>
            <template v-if="openYears.has(section.year)">
              <tr v-for="group in section.groups" :key="invoiceKey(group)" :data-invoice="group.invoicedOn">
                <td>{{ formatDate(group.invoicedOn) }}</td>
                <td>
                  <button v-if="group.reference" type="button" class="billing-tag" :title="t('invoices.editReference')" @click="openReference(group)">{{ group.reference }}</button>
                  <button v-else type="button" class="link" @click="openReference(group)">{{ t('invoices.addReference') }}</button>
                </td>
                <td class="billing-name">
                  <template v-if="group.clientFullName"><b>{{ group.clientFullName }}</b> <span class="muted">{{ group.clientName }}</span></template>
                  <b v-else>{{ clientLabel(group.clientName) }}</b>
                  <span class="muted"> · {{ group.projects.join(', ') }}</span>
                </td>
                <td class="number">{{ formatDuration(group.seconds) }}</td>
                <td class="number">{{ formatAmount(group.amount) }}</td>
                <td class="number">
                  <button type="button" class="link" :disabled="busy" @click="downloadInvoice(group)">{{ t('invoices.download') }}</button>
                  <span class="muted"> · </span>
                  <button type="button" class="billing-quiet" :title="t('invoices.clearHint')" :disabled="busy" @click="clearing = group">
                    {{ t('invoices.clear') }}
                  </button>
                </td>
              </tr>
            </template>
          </tbody>
          <tbody v-if="years.length === 0">
            <tr><td colspan="6" class="billing-empty">{{ t('invoices.empty') }}</td></tr>
          </tbody>
        </table>
      </div>
    </section>
  </main>

  <Dialog :visible="referenceEdit !== null" modal :header="t('invoices.referenceDialog.header')" class="entry-dialog" :draggable="false" @update:visible="referenceEdit = null">
    <form id="reference-form" class="dialog-form" @submit.prevent="saveReference">
      <p v-if="referenceEdit" class="muted">
        {{ t('invoices.referenceDialog.invoiceOf', {
          date: formatDate(referenceEdit.invoicedOn),
          client: referenceEdit.clientName === null ? clientLabel(null) : fullLabel(referenceEdit.clientName, referenceEdit.clientFullName),
        }) }}
      </p>
      <div class="field">
        <label for="invoice-reference">{{ t('invoices.referenceDialog.reference') }}</label><InputText id="invoice-reference" v-model="referenceText" fluid required />
      </div>
    </form>
    <template #footer>
      <Button :label="t('common.cancel')" text severity="secondary" @click="referenceEdit = null" />
      <Button type="submit" form="reference-form" :label="t('common.save')" :loading="busy" />
    </template>
  </Dialog>

  <ClearInvoiceDialog :visible="clearing !== null" :busy="busy" :message="clearMessage" @confirm="clearGroup" @close="clearing = null" />
</template>
