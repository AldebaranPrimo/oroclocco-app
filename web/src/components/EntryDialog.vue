<!--
  Finestra per creare o modificare una voce. Una voce fatturata si apre in sola lettura e offre l'unica azione ammessa:
  annullare la fatturazione, dopo una finestra di conferma (Esc chiude solo quella): la voce torna da fatturare e si può
  di nuovo modificare. «Elimina», su una voce non fatturata, chiede invece un secondo clic. «Duplica», su ogni voce già salvata, trasforma la finestra in
  una nuova voce con gli stessi dati, da spostare su un altro giorno o orario prima di aggiungerla; la copia non è mai
  fatturata. Nella tendina i progetti personali hanno la casetta; su una voce nuova, scegliere un progetto porta
  «Fatturabile» al valore del progetto, spento se il progetto è personale; una voce già salvata non cambia. La nota
  interna è solo per l'utente: il servizio non la esporta mai; la copia fatta con «Duplica» la conserva.
  Inizio e fine si scelgono a quarti d'ora (:00, :15, :30, :45); un orario già salvato fuori dai quarti resta fra le scelte
  finché non lo si cambia. Accanto a inizio e fine le ore della voce, ricalcolate mentre si cambiano gli orari. Sul
  computer la finestra è più larga di quelle semplici. Su un progetto a forfait, a destra di «Fatturabile» compaiono
  l'icona del pacchetto e i dati del forfait (quantità, importo, descrizione), come nella pagina «Anagrafica progetti».
  I testi vengono dall'area «entry» dei file delle lingue.
  Props: request (voce o orari da cui partire; null a finestra chiusa), projects, tasks, tags.
  Eventi: close, saved (dopo una scrittura riuscita, con la voce salvata, o null se è stata cancellata o sbloccata),
  failure (con l'errore da mostrare).
-->
<script lang="ts">
import type { Entry } from '../api'

export type DialogRequest =
  | { kind: 'new'; date: string; start: string; end: string }
  | { kind: 'edit'; entry: Entry }
</script>

<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import Button from 'openvue/button'
import Dialog from 'openvue/dialog'
import InputText from 'openvue/inputtext'
import MultiSelect from 'openvue/multiselect'
import Select from 'openvue/select'
import Textarea from 'openvue/textarea'
import ToggleSwitch from 'openvue/toggleswitch'
import { api, type EntryBody, type Project, type ProjectTask, type Tag } from '../api'
import { fixedSummary, fullLabel, type Choice } from '../shared'
import { addDays, formatDate, formatDuration } from '../time'
import ClearInvoiceDialog from './ClearInvoiceDialog.vue'
import PersonalIcon from './PersonalIcon.vue'

const props = defineProps<{ request: DialogRequest | null; projects: Project[]; tasks: ProjectTask[]; tags: Tag[] }>()
const emit = defineEmits<{ close: []; saved: [entry: Entry | null]; failure: [error: unknown] }>()
const { t } = useI18n()

const description = ref('')
const internalNote = ref('')
const projectId = ref<number | null>(null)
const taskId = ref<number | null>(null)
const tagIds = ref<number[]>([])
const billable = ref(false)
const date = ref('')
const start = ref('')
const end = ref('')
const busy = ref(false)
const confirming = ref(false)
const clearConfirm = ref(false)
const duplicating = ref(false)

// Voce da cui si è partiti; durante la duplicazione la finestra lavora su una voce nuova, entry è null.
const original = computed(() => (props.request?.kind === 'edit' ? props.request.entry : null))
const entry = computed(() => (duplicating.value ? null : original.value))
const invoiced = computed(() => entry.value?.invoicedOn != null)
const running = computed(() => entry.value?.running === true)
const visible = computed(() => props.request !== null)

// Un progetto archiviato non è fra quelli proposti, ma una voce già assegnata, e la sua copia, devono continuare a mostrarlo.
const projectOptions = computed<Choice[]>(() => {
  const options = props.projects.map((project) => ({ id: project.id, label: fullLabel(project.name, project.fullName), personal: project.clientPersonal }))
  const current = original.value
  if (current?.projectId != null && !props.projects.some((project) => project.id === current.projectId)) {
    options.push({ id: current.projectId, label: current.projectName ?? '', personal: current.clientPersonal })
  }
  return options
})
const taskOptions = computed(() => props.tasks.filter((task) => task.projectId === projectId.value))
// Progetto scelto se è a forfait: accanto a «Fatturabile» se ne mostrano i dati, perché le ore non fanno importo.
const fixedProject = computed(() => {
  const project = props.projects.find((candidate) => candidate.id === projectId.value)
  return project?.billingType === 'FIXED' ? project : null
})
const tagOptions = computed(() => {
  const missing = (original.value?.tags ?? []).filter((tag) => !props.tags.some((known) => known.id === tag.id))
  return [...props.tags, ...missing]
})

watch(() => props.request, (request) => {
  confirming.value = false
  clearConfirm.value = false
  duplicating.value = false
  if (request === null) return
  if (request.kind === 'new') {
    description.value = ''
    internalNote.value = ''
    projectId.value = null
    taskId.value = null
    tagIds.value = []
    billable.value = false
    date.value = request.date
    start.value = request.start
    end.value = request.end
    return
  }
  const current = request.entry
  description.value = current.description
  internalNote.value = current.internalNote
  projectId.value = current.projectId
  taskId.value = current.taskId
  tagIds.value = current.tags.map((tag) => tag.id)
  billable.value = current.billable
  date.value = current.start.slice(0, 10)
  start.value = current.start.slice(11, 16)
  end.value = current.end?.slice(11, 16) ?? ''
})

function onProjectChange(): void {
  if (!taskOptions.value.some((task) => task.id === taskId.value)) taskId.value = null
  if (entry.value !== null) return
  const project = props.projects.find((candidate) => candidate.id === projectId.value)
  billable.value = project !== undefined && project.billable && !project.clientPersonal
}

/** Il giorno finale coincide con quello iniziale, salvo una fine precedente all'inizio, che cade il giorno dopo. */
const endDate = () => (end.value < start.value ? addDays(date.value, 1) : date.value)

// Orari proposti: i quarti d'ora del giorno, più l'orario attuale se non cade su un quarto (voci vecchie o importate).
const QUARTERS = Array.from({ length: 96 }, (_, index) =>
  `${String(Math.floor(index / 4)).padStart(2, '0')}:${String((index % 4) * 15).padStart(2, '0')}`)
const withCurrent = (value: string) => (value && !QUARTERS.includes(value) ? [...QUARTERS, value].sort() : QUARTERS)
const startOptions = computed(() => withCurrent(start.value))
const endOptions = computed(() => withCurrent(end.value))

const toMinutes = (value: string) => Number(value.slice(0, 2)) * 60 + Number(value.slice(3, 5))

/** Ore della voce: dal timer per una voce in corso, altrimenti da inizio e fine, con la fine il giorno dopo se precede l'inizio. */
const hours = computed(() => {
  if (running.value) return formatDuration(entry.value!.durationSeconds)
  if (!start.value || !end.value) return '—'
  const minutes = (toMinutes(end.value) - toMinutes(start.value) + 1440) % 1440
  return formatDuration(minutes * 60)
})

async function run(action: () => Promise<Entry | null>): Promise<void> {
  busy.value = true
  try {
    emit('saved', await action())
  } catch (failure) {
    emit('failure', failure)
  } finally {
    busy.value = false
  }
}

function save(): Promise<void> {
  const body: EntryBody = {
    description: description.value,
    internalNote: internalNote.value,
    start: `${date.value}T${start.value}`,
    tagIds: tagIds.value,
    billable: billable.value,
  }
  if (!running.value) body.end = `${endDate()}T${end.value}`
  if (entry.value === null) {
    return run(() => api.addEntry({ ...body, projectId: projectId.value, taskId: taskId.value }))
  }
  const id = entry.value.id
  return run(() => api.updateEntry(id, {
    ...body,
    projectId: projectId.value,
    removeProject: projectId.value === null,
    taskId: taskId.value,
    removeTask: taskId.value === null,
  }))
}

/** Primo clic: chiede conferma cambiando la scritta; secondo clic: cancella la voce. */
function remove(): void {
  if (!confirming.value) {
    confirming.value = true
    return
  }
  void run(() => api.deleteEntry(entry.value!.id).then(() => null))
}

/** Passa a una voce nuova con i dati del modulo: si cambiano giorno e orari e si preme «Aggiungi». */
function duplicate(): void {
  confirming.value = false
  duplicating.value = true
}

/** Avviso della finestra di conferma per annullare la fatturazione della voce. */
const clearMessage = computed(() => {
  const current = entry.value
  if (current?.invoicedOn == null) return ''
  const date = formatDate(current.invoicedOn)
  return current.invoiceReference
    ? t('entry.clearInvoice.messageWithReference', { date, reference: current.invoiceReference })
    : t('entry.clearInvoice.message', { date })
})

/** Riga in testa a una voce fatturata: data e, se c'è, riferimento della fattura. */
const invoicedLine = computed(() => {
  const current = entry.value
  if (current?.invoicedOn == null) return ''
  const date = formatDate(current.invoicedOn)
  return current.invoiceReference
    ? t('entry.invoicedWithReference', { date, reference: current.invoiceReference })
    : t('entry.invoiced', { date })
})

const clearInvoice = () => run(() => api.clearInvoice([entry.value!.id]).then(() => null))
</script>

<template>
  <!-- Le finestre ascoltano Esc su tutta la pagina: con la conferma aperta, Esc deve chiudere solo quella. -->
  <Dialog :visible="visible" modal :header="entry ? t('entry.titleEdit') : t('entry.titleNew')" class="entry-dialog entry-dialog-wide" :draggable="false" :close-on-escape="!clearConfirm" @update:visible="emit('close')">
    <p v-if="invoiced" class="dialog-invoiced">
      {{ invoicedLine }}
      {{ t('entry.invoicedHint') }}
    </p>
    <form id="entry-form" class="dialog-form" @submit.prevent="save">
      <div class="field">
        <label for="entry-description">{{ t('entry.description') }}</label>
        <Textarea id="entry-description" v-model="description" rows="3" auto-resize fluid :disabled="invoiced" maxlength="3000" />
      </div>
      <div class="field">
        <label for="entry-internal-note">{{ t('entry.internalNote') }}</label>
        <Textarea id="entry-internal-note" v-model="internalNote" rows="2" auto-resize fluid :disabled="invoiced" maxlength="3000" aria-describedby="entry-internal-note-hint" />
        <p id="entry-internal-note-hint" class="field-hint">{{ t('entry.internalNoteHint') }}</p>
      </div>
      <div class="field">
        <label for="entry-project">{{ t('entry.project') }}</label>
        <Select v-model="projectId" input-id="entry-project" :options="projectOptions" option-label="label" option-value="id" filter show-clear fluid :placeholder="t('entry.noProject')" :disabled="invoiced" @change="onProjectChange">
          <template #option="{ option }"><span>{{ option.label }}</span><PersonalIcon v-if="option.personal" /></template>
        </Select>
      </div>
      <div v-if="taskOptions.length" class="field">
        <label for="entry-task">{{ t('entry.task') }}</label>
        <Select v-model="taskId" input-id="entry-task" :options="taskOptions" option-label="name" option-value="id" show-clear fluid :placeholder="t('entry.noTask')" :disabled="invoiced" />
      </div>
      <div class="field">
        <label for="entry-tags">{{ t('entry.tags') }}</label>
        <MultiSelect v-model="tagIds" input-id="entry-tags" :options="tagOptions" option-label="name" option-value="id" display="chip" fluid :placeholder="t('entry.noTags')" :disabled="invoiced" />
      </div>
      <div class="field-row">
        <div class="field">
          <label for="entry-date">{{ t('entry.day') }}</label>
          <InputText id="entry-date" v-model="date" type="date" fluid required :disabled="invoiced" />
        </div>
        <!-- Menu del browser e non un componente: con 96 orari la tastiera ci salta dentro scrivendo l'ora («14»). -->
        <div class="field">
          <label for="entry-start">{{ t('entry.start') }}</label>
          <select id="entry-start" v-model="start" class="p-inputtext p-component p-inputtext-fluid time-select" required :disabled="invoiced">
            <option v-for="option in startOptions" :key="option" :value="option">{{ option }}</option>
          </select>
        </div>
        <div class="field">
          <label for="entry-end">{{ t('entry.end') }}</label>
          <select id="entry-end" v-model="end" class="p-inputtext p-component p-inputtext-fluid time-select" :required="!running" :disabled="invoiced || running">
            <option v-if="running" value="">{{ t('entry.running') }}</option>
            <option v-for="option in endOptions" :key="option" :value="option">{{ option }}</option>
          </select>
        </div>
        <div class="field">
          <span class="field-label">{{ t('entry.hours') }}</span>
          <strong class="entry-dialog-hours" data-dialog-hours>{{ hours }}</strong>
        </div>
      </div>
      <div class="billable-row">
        <label class="field-switch"><ToggleSwitch v-model="billable" input-id="entry-billable" :disabled="invoiced" /> {{ t('entry.billable') }}</label>
        <p v-if="fixedProject" class="dialog-fixed" data-dialog-fixed>
          <span class="billable-mark fixed-mark" aria-hidden="true"><svg viewBox="0 0 12 12"><path d="M6 1 11 3.5v5L6 11 1 8.5v-5zM1 3.5 6 6l5-2.5M6 6v5" /></svg></span>
          <span><strong>{{ fixedSummary(fixedProject) }}</strong> — {{ t('entry.fixedNoAmount') }}<template v-if="fixedProject.fixedDescription"><br /><span class="muted">{{ fixedProject.fixedDescription }}</span></template></span>
        </p>
      </div>
    </form>
    <template #footer>
      <p v-if="confirming" class="dialog-confirm" role="alert">{{ t('entry.deleteWarning') }}</p>
      <Button v-if="invoiced" :label="t('entry.clearInvoice.confirm')" severity="warn" outlined :disabled="busy" @click="clearConfirm = true" />
      <Button v-else-if="entry" :label="confirming ? t('entry.deleteConfirm') : t('entry.delete')" severity="danger" text :loading="busy" @click="remove" />
      <Button v-if="entry" :label="t('entry.duplicate')" text severity="secondary" :disabled="busy" @click="duplicate" />
      <span class="dialog-spacer" />
      <!-- Accanto ad «Annulla fatturazione» un semplice «Annulla» si confonderebbe: la voce fatturata si può solo chiudere. -->
      <Button :label="invoiced ? t('common.close') : t('common.cancel')" text severity="secondary" @click="emit('close')" />
      <Button v-if="!invoiced" type="submit" form="entry-form" :label="entry ? t('common.save') : t('entry.add')" :loading="busy" />
    </template>
  </Dialog>

  <ClearInvoiceDialog :visible="clearConfirm && invoiced" :busy="busy" :message="clearMessage" @confirm="clearInvoice" @close="clearConfirm = false" />
</template>
