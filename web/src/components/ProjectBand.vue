<!--
  Banda di dettaglio di un progetto nella pagina «Progetti», uguale nelle tre viste: fissa sul lato destro, resta aperta
  mentre si sceglie un altro progetto (il contenuto si aggiorna) e si chiude con il pulsante o con Esc (con il fuoco nella
  banda lo intercetta la banda, altrove la pagina; una tendina aperta lo usa per chiudersi). Mostra classe di fatturazione, ultima attività con la fonte, ore e fase; riga di stato e prossimo passo, in sola
  lettura, con la loro data e quanto sono vecchi; le ore delle otto settimane delle due serie, ore macchina e ore uomo,
  distinte e mai sommate; le cartelle di lavoro abbinate.
  Si cambiano qui, salvati appena scelti, la fase e il cliente (stesse scelte di «Anagrafica progetti», la casetta per i
  clienti personali; il cliente attuale compare anche se archiviato). Se il servizio rifiuta il cambio di cliente perché il
  progetto ha voci fatturate (risposta 409) compaiono il suo messaggio e «Deriva un progetto nuovo», che chiede
  il codice (proposto: il codice vecchio seguito da «2») e crea il progetto nuovo sotto il cliente scelto; poi la banda
  passa al progetto nuovo. Se il cliente scelto era «nessuno», una riga dice di scegliere un cliente per derivare. Ogni
  altro errore è un avviso e la tendina torna com'era.
  Ciò che si sta scrivendo e le tendine aperte restano quando la pagina rilegge i dati; si azzerano solo cambiando progetto.
  Props: item (overview.ts, overviewItems), weeks e today (dalla panoramica del servizio), clients (tutti i clienti).
  Eventi: close (chiudere la banda), saved (dati cambiati, da rileggere), derived (id del progetto nuovo da aprire).
  Testi nei file delle lingue, area «band» (fasi, età e fonti delle ore nell'area «overview»).
-->
<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import Button from 'openvue/button'
import InputText from 'openvue/inputtext'
import Select, { type SelectChangeEvent } from 'openvue/select'
import { api, isClientChangeRefused, type Client, type ProjectPhase } from '../api'
import { activitySource, ageLabel, BILLING_LABELS, daysBetween, formatHours, formatShortDay, PHASES, SOURCE_LABELS, type OverviewItem } from '../overview'
import { fullLabel, useFailureToast } from '../shared'
import { formatDate, localParts } from '../time'
import PersonalIcon from './PersonalIcon.vue'

const props = defineProps<{ item: OverviewItem; weeks: string[]; today: string; clients: Client[] }>()
const emit = defineEmits<{ close: []; saved: []; derived: [id: number] }>()

const reportFailure = useFailureToast()
const { t } = useI18n()

/** Scelte della tendina delle fasi, con le etichette nella lingua attiva (ricalcolate a un cambio di lingua). */
const phaseOptions = computed(() => PHASES.map((phase) => ({ code: phase.code, label: phase.label })))
/**
 * Stesse scelte di «Anagrafica progetti», i clienti non archiviati con sigla e denominazione completa, più il cliente
 * attuale del progetto anche se archiviato: senza, la tendina mostrerebbe «Nessun cliente» per un progetto che ne ha uno.
 */
const clientOptions = computed(() => props.clients
  .filter((client) => !client.archived || client.id === props.item.line.clientId)
  .map((client) => ({ id: client.id, label: fullLabel(client.name, client.fullName), personal: client.personal })))

const phaseModel = ref<ProjectPhase | null>(props.item.line.phase)
const clientModel = ref<number | null>(props.item.line.clientId)
/** Cambio di cliente rifiutato dal servizio: il suo messaggio e il cliente scelto, per la derivazione. */
const refusal = ref<{ message: string; clientId: number | null } | null>(null)
/** Codice del progetto da derivare mentre lo si scrive; null quando la richiesta non è aperta. */
const deriveName = ref<string | null>(null)
const busy = ref(false)

// Cambiando progetto la banda riparte da capo; le riletture dello stesso progetto aggiornano solo i valori salvati.
watch(() => props.item.line.id, () => {
  phaseModel.value = props.item.line.phase
  clientModel.value = props.item.line.clientId
  refusal.value = null
  deriveName.value = null
})
watch(() => props.item.line.phase, (phase) => { phaseModel.value = phase })
watch(() => props.item.line.clientId, (clientId) => { clientModel.value = clientId })

const line = computed(() => props.item.line)
const clientById = computed(() => new Map(props.clients.map((client) => [client.id, client])))
const refusedClient = computed(() => (refusal.value?.clientId == null ? null : clientById.value.get(refusal.value.clientId) ?? null))

/** Ultima attività in parole, con la data e la fonte. */
const activity = computed(() => {
  const last = line.value.lastActivity
  if (!last) return null
  return { age: ageLabel(props.item.days), date: formatDate(last.date), source: activitySource(last.source) }
})

/** Data della riga di stato nel fuso dell'utente e quanto è vecchia; null se nessuna sessione l'ha mai scritta. */
const statusDate = computed(() => {
  if (!line.value.statusUpdatedAt) return null
  const date = localParts(line.value.statusUpdatedAt).date
  return { date: formatDate(date), age: ageLabel(daysBetween(date, props.today)) }
})

/** Le due serie delle otto settimane, sulla stessa scala, con l'ultima settimana in corso più tenue. */
const series = computed(() => {
  const max = Math.max(0.01, ...line.value.machineHours, ...line.value.humanHours)
  return [
    { key: 'machine', label: t('band.seriesMachine'), hours: line.value.machineHours },
    { key: 'human', label: t('band.seriesHuman'), hours: line.value.humanHours },
  ].map((row) => ({ ...row, bars: row.hours.map((hours) => ({ hours, height: hours > 0 ? Math.max(2, Math.round((hours / max) * 36)) : 0 })) }))
})

// Una risposta può arrivare quando la banda mostra già un altro progetto: allora l'errore va solo nell'avviso, e la
// tendina e il riquadro del rifiuto del progetto mostrato non si toccano.
const stillShowing = (id: number) => line.value.id === id

async function changePhase(event: SelectChangeEvent): Promise<void> {
  const id = line.value.id
  const phase = event.value as ProjectPhase | null
  try {
    await api.updateProject(id, phase === null ? { removePhase: true } : { phase })
    emit('saved')
  } catch (failure) {
    if (stillShowing(id)) phaseModel.value = line.value.phase
    reportFailure(failure)
  }
}

async function changeClient(event: SelectChangeEvent): Promise<void> {
  const id = line.value.id
  const clientId = event.value as number | null
  refusal.value = null
  deriveName.value = null
  try {
    await api.updateProject(id, clientId === null ? { removeClient: true } : { clientId })
    emit('saved')
  } catch (failure) {
    if (!stillShowing(id)) {
      reportFailure(failure)
      return
    }
    // Il progetto resta dov'era: la tendina torna al cliente salvato. Solo il rifiuto per le voci fatturate (409) apre il
    // riquadro con la derivazione; ogni altro errore è un avviso come altrove.
    clientModel.value = line.value.clientId
    if (isClientChangeRefused(failure)) refusal.value = { message: failure.message, clientId }
    else reportFailure(failure)
  }
}

/**
 * Esc chiude la banda anche con il fuoco su una tendina chiusa, che lo ferma senza usarlo (OpenVue): per questo lo si
 * intercetta qui, in fase di cattura, prima della tendina. Con la tendina aperta (aria-expanded) Esc chiude solo lei.
 */
function onKeydown(event: KeyboardEvent): void {
  if (event.key !== 'Escape') return
  if ((event.target as Element | null)?.getAttribute?.('aria-expanded') === 'true') return
  event.stopPropagation()
  emit('close')
}

const startDerive = () => { deriveName.value = `${line.value.name}2` }

async function derive(): Promise<void> {
  const target = refusal.value?.clientId
  if (target == null || deriveName.value === null) return
  busy.value = true
  try {
    const result = await api.deriveProject(line.value.id, target, deriveName.value.trim())
    emit('derived', result.new.id)
  } catch (failure) {
    reportFailure(failure)
  } finally {
    busy.value = false
  }
}
</script>

<template>
  <aside class="band" :aria-label="t('band.label')" data-project-band @keydown.capture="onKeydown">
    <div class="band-head" :style="{ '--band': item.clientColor }">
      <h2 class="band-title" data-band-title><PersonalIcon v-if="line.clientPersonal" />{{ item.title }}</h2>
      <button type="button" class="band-close" :aria-label="t('band.close')" :title="t('band.closeTitle')" @click="emit('close')">
        <svg width="12" height="12" viewBox="0 0 12 12" aria-hidden="true"><path d="M1 1l10 10M11 1L1 11" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" /></svg>
      </button>
    </div>
    <div class="band-body">
      <p class="band-tags">
        <span class="band-code">{{ line.name }}</span>
        <span>{{ line.missingRate ? t('band.withoutRate', { billing: BILLING_LABELS[line.billingClass] }) : BILLING_LABELS[line.billingClass] }}</span>
      </p>

      <dl class="band-stats">
        <div class="band-stat">
          <dt>{{ t('band.lastActivity') }}</dt>
          <dd v-if="activity" :class="{ 'band-warn': item.stale }">{{ activity.age }}<small>{{ activity.date }} · {{ activity.source }}</small></dd>
          <dd v-else class="band-unset">{{ t('band.neverWorked') }}</dd>
        </div>
        <div class="band-stat">
          <dt>{{ t('band.hours8Weeks') }}</dt>
          <dd class="band-gold" data-band-total>{{ formatHours(item.total) }}<small>{{ SOURCE_LABELS[item.source] }}</small></dd>
        </div>
      </dl>

      <div class="field">
        <label for="band-phase">{{ t('band.phase') }}</label>
        <Select
          v-model="phaseModel"
          input-id="band-phase"
          :aria-label="t('band.phase')"
          :options="phaseOptions"
          option-label="label"
          option-value="code"
          show-clear
          fluid
          size="small"
          :placeholder="t('overview.phases.NONE')"
          @change="changePhase"
        />
      </div>

      <div class="field">
        <label for="band-client">{{ t('band.client') }} <PersonalIcon v-if="line.clientPersonal" :label="t('clients.personal')" /></label>
        <Select
          v-model="clientModel"
          input-id="band-client"
          :aria-label="t('band.client')"
          :options="clientOptions"
          option-label="label"
          option-value="id"
          show-clear
          fluid
          size="small"
          :placeholder="t('band.noClient')"
          @change="changeClient"
        >
          <template #option="{ option }"><span>{{ option.label }}</span><PersonalIcon v-if="option.personal" :label="t('clients.personal')" /></template>
        </Select>
        <div v-if="refusal" class="band-refused" data-band-refused>
          <p>{{ refusal.message }}</p>
          <p v-if="refusal.clientId === null" class="field-hint" data-band-derive-needs-client>{{ t('band.deriveNeedsClient') }}</p>
          <Button v-if="refusedClient && deriveName === null" :label="t('band.deriveStart')" size="small" @click="startDerive" />
          <form v-if="refusedClient && deriveName !== null" class="band-derive" @submit.prevent="derive">
            <label for="band-derive-name">{{ t('band.deriveName') }}</label>
            <div class="band-derive-row">
              <InputText id="band-derive-name" v-model="deriveName" size="small" required />
              <Button type="submit" :label="t('band.derive')" size="small" :disabled="busy" />
              <Button :label="t('common.cancel')" text size="small" severity="secondary" @click="deriveName = null" />
            </div>
            <p class="field-hint">{{ t('band.deriveHint', { client: refusedClient.name, closed: t('overview.phases.CLOSED') }) }}</p>
          </form>
        </div>
      </div>

      <section class="band-section">
        <h3>{{ t('band.status') }}</h3>
        <p class="band-status" :class="{ muted: !line.statusText }" data-band-status>{{ line.statusText || '—' }}</p>
        <h3>{{ t('band.nextStep') }}</h3>
        <p :class="{ muted: !line.nextStep }" data-band-next>{{ line.nextStep ? `→ ${line.nextStep}` : '—' }}</p>
        <p class="band-sub" data-band-status-date>
          <template v-if="statusDate">{{ t('band.statusWritten', { date: statusDate.date, age: statusDate.age }) }}</template>
          <template v-else>{{ t('band.statusNever') }}</template>
        </p>
      </section>

      <section class="band-section band-hours">
        <h3>{{ t('band.hoursPerWeek') }}</h3>
        <div class="band-chart">
          <template v-for="row in series" :key="row.key">
            <span class="band-chart-label">{{ row.label }}</span>
            <span v-for="(bar, index) in row.bars" :key="index" class="band-bar" :class="{ 'band-bar-partial': index === row.bars.length - 1 }" :data-band-hours="row.key">
              <b :class="{ zero: bar.hours === 0 }">{{ bar.hours ? formatHours(bar.hours) : '–' }}</b>
              <span class="band-track"><span class="band-fill" :class="`band-fill-${row.key}`" :style="{ height: `${bar.height}px` }" /></span>
            </span>
          </template>
          <span />
          <span v-for="(week, index) in weeks" :key="week" class="band-week">{{ formatShortDay(week) }}{{ index === weeks.length - 1 ? '*' : '' }}</span>
        </div>
        <p class="band-sub">
          {{ t('band.hoursNote') }}
          <template v-if="line.machineSharedWith.length">
            {{ t('band.sharedNote', { names: line.machineSharedWith.map((other) => other.name).join(', ') }) }}
          </template>
        </p>
      </section>

      <section class="band-section">
        <h3>{{ t('band.folders') }}</h3>
        <ul v-if="line.folders.length" class="band-folders">
          <li v-for="folder in line.folders" :key="folder" class="machine-folder">{{ folder }}</li>
        </ul>
        <p v-else class="muted">{{ t('band.noFolders') }}</p>
      </section>
    </div>
  </aside>
</template>
