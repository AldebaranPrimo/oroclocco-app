<!--
  Pagina «Anagrafica progetti»: elenco con la ricerca, aggiunta, modifica e archiviazione dei progetti, con le stesse regole
  dell'MCP (il colpo d'occhio sull'avanzamento è la pagina «Progetti», ProjectsOverviewView.vue).
  Qui si indicano la denominazione completa, la persona di riferimento e come si fattura il progetto, che compaiono nelle
  esportazioni: a ore, con una tariffa propria o, se la si lascia vuota, quella ereditata dal cliente (segnata «cliente»
  nell'elenco); oppure a forfait, con importo, quantità facoltativa in giornate o ore e una breve descrizione.
  I progetti di un cliente segnato «Cliente personale» hanno la casetta accanto alla sigla.
  Colore: di norma il progetto usa una sfumatura del colore del cliente, calcolata dal servizio; nella finestra si può
  scegliere un colore proprio («Scegli un colore») e toglierlo («Torna alla sfumatura del cliente»). Il colore si manda al
  servizio solo se lo si è cambiato. In elenco il pallino ha il colore del progetto con l'anello di quello del cliente.
  Elenco e clienti si rileggono da soli quando i dati cambiano da un'altra strada; una finestra aperta resta com'è.
  Testi nei file delle lingue, area «projects»; importi e quantità si mostrano e si leggono nel formato della lingua scelta.
-->
<script setup lang="ts">
import { computed, onMounted, reactive, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import Button from 'openvue/button'
import Dialog from 'openvue/dialog'
import InputText from 'openvue/inputtext'
import Select from 'openvue/select'
import SelectButton from 'openvue/selectbutton'
import ToggleSwitch from 'openvue/toggleswitch'
import { api, type BillingType, type Client, type FixedUnit, type Project, type ProjectBody } from '../api'
import { intlLocale } from '../i18n'
import { useLiveReload } from '../live'
import { colorOrNeutral, fixedSummary, formatCents, formatRate, fullLabel, parseDecimal, sameColor, useFailureToast, type Choice } from '../shared'
import MenuButton from './MenuButton.vue'
import PersonalIcon from './PersonalIcon.vue'

const reportFailure = useFailureToast()
const { t } = useI18n()

const billingTypeOptions = computed<{ label: string; value: BillingType }[]>(() => [
  { label: t('projects.hourly'), value: 'HOURLY' },
  { label: t('projects.fixed'), value: 'FIXED' },
])
const fixedUnitOptions = computed<{ label: string; value: FixedUnit }[]>(() => [
  { label: t('projects.unitDays'), value: 'DAYS' },
  { label: t('projects.unitHours'), value: 'HOURS' },
])

/**
 * Numero come lo si scrive in un campo della finestra, nel formato della lingua scelta e senza separatore delle migliaia,
 * così parseDecimal lo rilegge senza ambiguità: 62,5 in italiano, 62.5 in inglese. digits: cifre decimali al più (2 per
 * gli importi, di più per le quantità); il limite evita le code di cifre dei numeri binari, come 19,989999….
 */
const editableNumber = (value: number, digits = 2) =>
  new Intl.NumberFormat(intlLocale(), { useGrouping: false, maximumFractionDigits: digits }).format(value)

/** Valori della finestra per un progetto nuovo; color è il colore proprio, '' per la sfumatura del cliente. */
const emptyForm = () => ({
  name: '',
  fullName: '',
  clientId: null as number | null,
  contactPerson: '',
  color: '',
  billable: true,
  billingType: 'HOURLY' as BillingType,
  rate: '',
  fixedAmount: '',
  fixedQuantity: '',
  fixedUnit: 'DAYS' as FixedUnit,
  fixedDescription: '',
  note: '',
})

const clients = ref<Client[]>([])
const projects = ref<Project[]>([])
const search = ref('')
const showArchived = ref(false)
const editing = ref<Project | 'new' | null>(null)
const form = reactive(emptyForm())

const clientById = computed(() => new Map(clients.value.map((client) => [client.id, client])))
const clientOptions = computed<Choice[]>(() => clients.value
  .filter((client) => !client.archived)
  .map((client) => ({ id: client.id, label: fullLabel(client.name, client.fullName) })))

/** Cosa vale lasciando vuota la tariffa: quella del cliente scelto nella finestra, se ne ha una. */
const inheritedRateHint = computed(() => {
  const cents = form.clientId === null ? null : clientById.value.get(form.clientId)?.hourlyRateCents ?? null
  return cents === null ? t('projects.noRate') : t('projects.inheritedRate', { amount: formatCents(cents) })
})

/** Colore del cliente scelto nella finestra, grigio senza cliente. */
const formClientColor = computed(() => colorOrNeutral(form.clientId === null ? '' : clientById.value.get(form.clientId)?.effectiveColor))

/**
 * Sfumatura mostrata finché il progetto non ha un colore proprio. La calcola il servizio: per un progetto che la usa già
 * e resta con lo stesso cliente è quella attuale; altrimenti (progetto nuovo, cliente cambiato, colore proprio appena
 * tolto) non si conosce prima di salvare e si mostra il colore del cliente, da cui la sfumatura parte.
 */
const derivedPreview = computed(() => {
  const current = editing.value
  if (current !== null && current !== 'new' && current.color === '' && current.clientId === form.clientId) return colorOrNeutral(current.effectiveColor)
  return formClientColor.value
})

/** Mostra il campo del colore proprio, partendo dalla sfumatura che il progetto ha ora. */
const chooseColor = () => { form.color = derivedPreview.value }

const visibleProjects = computed(() => {
  const needle = search.value.trim().toLowerCase()
  return projects.value.filter((project) =>
    (showArchived.value || !project.archived)
    && (needle === '' || [project.name, project.fullName, project.clientName ?? '', clientFullName(project), project.contactPerson]
      .some((text) => text.toLowerCase().includes(needle))))
})

/** Denominazione completa del cliente del progetto; vuota se il progetto non ha cliente o il cliente non ce l'ha. */
function clientFullName(project: Project): string {
  return project.clientId === null ? '' : clientById.value.get(project.clientId)?.fullName ?? ''
}

// Le riletture possono sovrapporsi (dopo un salvataggio e all'avviso del servizio): vale solo l'ultima risposta.
let loadRequest = 0
async function load(): Promise<void> {
  const current = ++loadRequest
  try {
    const [loadedClients, loadedProjects] = await Promise.all([api.clients(true), api.projects(true)])
    if (current !== loadRequest) return
    clients.value = loadedClients
    projects.value = loadedProjects
  } catch (failure) {
    if (current === loadRequest) reportFailure(failure)
  }
}

onMounted(load)
useLiveReload(load)

function open(project: Project | 'new'): void {
  editing.value = project
  Object.assign(form, project === 'new'
    ? emptyForm()
    : {
        name: project.name,
        fullName: project.fullName,
        clientId: project.clientId,
        contactPerson: project.contactPerson,
        color: project.color,
        billable: project.billable,
        billingType: project.billingType,
        rate: project.hourlyRateCents === null ? '' : editableNumber(project.hourlyRateCents / 100),
        fixedAmount: project.fixedAmountCents === null ? '' : editableNumber(project.fixedAmountCents / 100),
        fixedQuantity: project.fixedQuantity === null ? '' : editableNumber(project.fixedQuantity, 6),
        fixedUnit: project.fixedUnit,
        fixedDescription: project.fixedDescription,
        note: project.note,
      })
}

/** Esegue la scrittura, chiude la finestra e ricarica l'elenco; in caso di errore lo mostra e lascia la finestra aperta. */
async function perform(action: () => Promise<unknown>): Promise<void> {
  try {
    await action()
    editing.value = null
    await load()
  } catch (failure) {
    reportFailure(failure)
  }
}

/**
 * Campi della tariffa scelta, letti dalla finestra: importi in euro nel formato della lingua scelta, salvati in centesimi.
 * A ore, la tariffa vuota fa ereditare quella del cliente; a forfait l'importo è obbligatorio e la quantità facoltativa.
 * Restituisce il messaggio da mostrare se un valore non va bene: un numero non valido o ambiguo (parseDecimal dà NaN) ha
 * il messaggio comune dei numeri, un valore fuori misura quello del suo campo.
 */
function billingFields(): ProjectBody | string {
  if (form.billingType === 'HOURLY') {
    const rate = parseDecimal(form.rate, true)
    if (rate !== null && Number.isNaN(rate)) return t('common.invalidNumber')
    if (rate !== null && rate < 0) return t('projects.invalidRate')
    return { billingType: 'HOURLY', hourlyRateCents: rate, removeHourlyRate: rate === null }
  }
  const amount = parseDecimal(form.fixedAmount, true)
  if (amount !== null && Number.isNaN(amount)) return t('common.invalidNumber')
  if (amount === null || amount <= 0) return t('projects.fixedAmountRequired')
  const quantity = parseDecimal(form.fixedQuantity)
  if (quantity !== null && Number.isNaN(quantity)) return t('common.invalidNumber')
  if (quantity !== null && quantity <= 0) return t('projects.invalidQuantity')
  return {
    billingType: 'FIXED',
    fixedAmountCents: amount,
    fixedQuantity: quantity,
    removeFixedQuantity: quantity === null,
    fixedUnit: form.fixedUnit,
    fixedDescription: form.fixedDescription,
  }
}

function save(): Promise<void> {
  const current = editing.value
  const billing = billingFields()
  if (typeof billing === 'string') {
    reportFailure(new Error(billing))
    return Promise.resolve()
  }
  const body: ProjectBody = {
    name: form.name,
    fullName: form.fullName,
    clientId: form.clientId,
    removeClient: form.clientId === null,
    contactPerson: form.contactPerson,
    billable: form.billable,
    ...billing,
    note: form.note,
  }
  // Un colore non toccato non si manda: il servizio lascia com'è il colore proprio, o la sfumatura.
  if (!sameColor(form.color, current === 'new' || current === null ? '' : current.color)) body.color = form.color
  return perform(() => (current === 'new' || current === null ? api.addProject(body) : api.updateProject(current.id, body)))
}

const toggleArchived = (project: Project) => perform(() => api.archiveProject(project.id, !project.archived))
</script>

<template>
  <header class="toolbar">
    <MenuButton />
    <div class="toolbar-nav">
      <h1 class="toolbar-title">{{ t('menu.pages.projects') }}</h1>
    </div>
    <div class="toolbar-tools">
      <InputText v-model="search" :placeholder="t('projects.search')" :aria-label="t('projects.searchLabel')" size="small" />
      <label class="toolbar-switch"><ToggleSwitch v-model="showArchived" input-id="show-archived" /> {{ t('projects.showArchived') }}</label>
      <Button :label="t('projects.newProject')" size="small" @click="open('new')" />
    </div>
  </header>

  <main class="catalog">
    <div class="catalog-scroll">
      <table class="catalog-table">
        <thead>
          <tr>
            <th>{{ t('projects.name') }}</th><th>{{ t('projects.fullName') }}</th><th>{{ t('projects.client') }}</th><th>{{ t('projects.contact') }}</th>
            <th class="number">{{ t('projects.rateColumn') }}</th><th>{{ t('projects.billable') }}</th><th />
          </tr>
        </thead>
        <tbody>
          <tr v-for="project in visibleProjects" :key="project.id" :class="{ archived: project.archived }" :data-project="project.name">
            <td><span
              class="swatch swatch-duo"
              :style="{ '--client': colorOrNeutral(project.clientColor), background: colorOrNeutral(project.effectiveColor) }"
              :data-client-color="colorOrNeutral(project.clientColor)"
              :data-project-color="colorOrNeutral(project.effectiveColor)"
            /><button type="button" class="link" @click="open(project)">{{ project.name }}</button><PersonalIcon v-if="project.clientPersonal" /></td>
            <td><span v-if="project.fullName">{{ project.fullName }}</span><span v-else class="missing">{{ t('projects.missing') }}</span></td>
            <td>
              <template v-if="clientFullName(project)">{{ clientFullName(project) }} <span class="muted">{{ project.clientName }}</span></template>
              <template v-else>{{ project.clientName ?? '' }}</template>
            </td>
            <td><span v-if="project.contactPerson">{{ project.contactPerson }}</span><span v-else class="missing">{{ t('projects.missing') }}</span></td>
            <td class="number" data-rate>
              <template v-if="project.billingType === 'FIXED'">{{ fixedSummary(project) }}</template>
              <template v-else>
                {{ formatRate(project.effectiveHourlyRateCents) }}<span v-if="project.hourlyRateCents === null && project.effectiveHourlyRateCents !== null" class="muted">{{ ` ${t('projects.fromClient')}` }}</span>
              </template>
            </td>
            <td>{{ project.billable ? t('projects.yes') : t('projects.no') }}</td>
            <td class="actions"><Button :label="project.archived ? t('projects.restore') : t('projects.archive')" text size="small" severity="secondary" @click="toggleArchived(project)" /></td>
          </tr>
        </tbody>
      </table>
    </div>
  </main>

  <Dialog :visible="editing !== null" modal :header="editing === 'new' ? t('projects.newProject') : t('projects.project')" class="entry-dialog" :draggable="false" @update:visible="editing = null">
    <form id="project-form" class="dialog-form" @submit.prevent="save">
      <div class="field"><label for="project-name">{{ t('projects.name') }}</label><InputText id="project-name" v-model="form.name" fluid required /></div>
      <div class="field"><label for="project-full-name">{{ t('projects.fullName') }}</label><InputText id="project-full-name" v-model="form.fullName" fluid /></div>
      <div class="field">
        <label for="project-client">{{ t('projects.client') }}</label>
        <Select v-model="form.clientId" input-id="project-client" :options="clientOptions" option-label="label" option-value="id" show-clear fluid :placeholder="t('projects.noClient')" />
      </div>
      <div class="field"><label for="project-contact">{{ t('projects.contact') }}</label><InputText id="project-contact" v-model="form.contactPerson" fluid /></div>
      <div class="field">
        <span class="field-label">{{ t('projects.ownColor') }}</span>
        <div v-if="form.color === ''" class="color-field">
          <span class="swatch swatch-duo" :style="{ '--client': formClientColor, background: derivedPreview }" />
          <span class="muted">{{ t('projects.clientShade') }}</span>
          <button type="button" class="link" @click="chooseColor">{{ t('projects.chooseColor') }}</button>
        </div>
        <div v-else class="color-field">
          <input id="project-color" v-model="form.color" class="color-input" type="color" :aria-label="t('projects.ownColor')" />
          <button type="button" class="link" @click="form.color = ''">{{ t('projects.backToShade') }}</button>
        </div>
      </div>
      <div class="field">
        <span id="project-billing-type-label" class="field-label">{{ t('projects.billingType') }}</span>
        <SelectButton
          v-model="form.billingType"
          :options="billingTypeOptions"
          option-label="label"
          option-value="value"
          :allow-empty="false"
          aria-labelledby="project-billing-type-label"
        />
      </div>
      <div v-if="form.billingType === 'HOURLY'" class="field">
        <label for="project-rate">{{ t('projects.rate') }}</label>
        <InputText id="project-rate" v-model="form.rate" inputmode="decimal" :placeholder="inheritedRateHint" fluid />
      </div>
      <template v-else>
        <div class="field-row">
          <div class="field"><label for="project-fixed-amount">{{ t('projects.fixedAmount') }}</label><InputText id="project-fixed-amount" v-model="form.fixedAmount" inputmode="decimal" fluid required /></div>
          <div class="field"><label for="project-fixed-quantity">{{ t('projects.fixedQuantity') }}</label><InputText id="project-fixed-quantity" v-model="form.fixedQuantity" inputmode="decimal" fluid /></div>
          <div class="field">
            <label for="project-fixed-unit">{{ t('projects.fixedUnit') }}</label>
            <Select v-model="form.fixedUnit" input-id="project-fixed-unit" :options="fixedUnitOptions" option-label="label" option-value="value" fluid />
          </div>
        </div>
        <div class="field">
          <label for="project-fixed-description">{{ t('projects.fixedDescription') }}</label>
          <InputText id="project-fixed-description" v-model="form.fixedDescription" fluid />
        </div>
      </template>
      <div class="field"><label for="project-note">{{ t('projects.note') }}</label><InputText id="project-note" v-model="form.note" fluid /></div>
      <label class="field-switch"><ToggleSwitch v-model="form.billable" input-id="project-billable" /> {{ t('projects.billable') }}</label>
    </form>
    <template #footer>
      <Button :label="t('common.cancel')" text severity="secondary" @click="editing = null" />
      <Button type="submit" form="project-form" :label="editing === 'new' ? t('projects.add') : t('common.save')" />
    </template>
  </Dialog>
</template>
