<!--
  Pagina «Ore macchina»: confronto, nel periodo scelto, fra le ore macchina (il tempo lavorato da Claude nelle sessioni di
  Claude Code, registrato dallo script strumenti/ore-macchina) e le ore uomo (le voci), per giorno e gruppo di progetti, con
  il numero delle sessioni; sopra, i totali del periodo per gruppo. Il gruppo sono i progetti della cartella di lavoro, di
  solito uno solo; più progetti alla pari (un progetto e il suo forfait) fanno una riga con i nomi uniti da « + ».
  Serve a trovare le ore uomo dimenticate: un giorno «scoperto» (ore macchina oltre la soglia del servizio, nessuna ora uomo
  sui progetti del gruppo, almeno un progetto non personale: le regole stanno nel servizio) ha un segno discreto, e
  l'interruttore «Solo giorni scoperti» lascia solo quelli. Un giorno che l'utente ha chiesto di non vedere più (dall'MCP) resta
  con il segno «ignorato» e non conta fra i giorni scoperti. Più ore macchina che ore uomo non è un'anomalia e non si segnala. Le ore delle
  cartelle di lavoro non abbinate a un progetto compaiono con la cartella; se ce ne sono, un rimando porta alla pagina
  «Cartelle di lavoro», dove si abbinano (una funzione per pagina). Le cartelle temporanee (appoggio delle sessioni, aree di
  prova di Claude Desktop) compaiono come «temporanea» e non contano fra quelle da abbinare; una temporanea usata in più
  giorni ha un avviso a parte, perché sta diventando un progetto vero. Le ore macchina non entrano mai in esportazione e
  fatturazione: qui si leggono soltanto.
  Un clic sul progetto di una riga apre la finestra delle sessioni del gruppo in quel giorno (orari, ramo git), da cui si può
  cancellare una sessione registrata per errore: il giro successivo dello script la registra di nuovo finché la sua
  trascrizione esiste.
  La pagina si rilegge da sola quando i dati cambiano da un'altra strada (lo script, l'MCP); periodo, filtro e finestra
  aperta restano come sono. Testi nei file delle lingue, area «machineHours».
-->
<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import { I18nT, useI18n } from 'vue-i18n'
import Button from 'openvue/button'
import Dialog from 'openvue/dialog'
import InputText from 'openvue/inputtext'
import ToggleSwitch from 'openvue/toggleswitch'
import { api, type MachineComparison, type MachineComparisonLine, type MachineSession } from '../api'
import { useLiveReload } from '../live'
import { currentPage } from '../menu'
import { useBusyAction } from '../shared'
import { formatDuration, formatLongDay, formatPeriod, periodRange, type PeriodKind } from '../time'
import MenuButton from './MenuButton.vue'

/** Totali del periodo di un gruppo di progetti, o di una cartella da abbinare. */
interface ProjectTotal { key: string; line: MachineComparisonLine; machineSeconds: number; humanSeconds: number; uncoveredDays: number }

/** Righe di un giorno, con i totali del giorno. */
interface DayGroup { date: string; lines: MachineComparisonLine[]; machineSeconds: number; humanSeconds: number }

const { busy, perform, reportFailure } = useBusyAction()
const { t } = useI18n()

/** Scorciatoie del periodo offerte dalla pagina; le scritte vengono dai file delle lingue (machineHours.periods). */
const periodOptions: PeriodKind[] = ['last30', 'thisMonth', 'lastMonth', 'custom']

const period = ref<PeriodKind>('last30')
const customFrom = ref('')
const customTo = ref('')
const onlyUncovered = ref(false)
const comparison = ref<MachineComparison | null>(null)
const unmatchedCount = ref(0)
const anomalyCount = ref(0)

const range = computed(() => periodRange(period.value, { from: customFrom.value, to: customTo.value }))
const rangeLabel = computed(() => formatPeriod(range.value))

/** Riga di una cartella da abbinare: nessun progetto. */
const unlinked = (line: MachineComparisonLine) => line.projectIds.length === 0
const lineKey = (line: MachineComparisonLine) => (unlinked(line) ? `f:${line.folder}` : `p:${line.projectIds.join(',')}`)
const projectLabel = (line: MachineComparisonLine) => [line.projectName, line.clientName].filter(Boolean).join(' · ')
/** Stato di una riga senza progetti: cartella temporanea, che non si abbina, o cartella da abbinare. */
const folderState = (line: MachineComparisonLine) => t(line.temporary ? 'machineHours.temporary' : 'machineHours.toLink')
/** Giorno in parole con l'iniziale maiuscola, «Mercoledì 18 novembre». */
const dayLabel = (date: string) => {
  const label = formatLongDay(`${date}T12:00:00Z`)
  return label.charAt(0).toUpperCase() + label.slice(1)
}

/** Totali per gruppo, dal più lavorato da Claude; le cartelle da abbinare in fondo. */
const totals = computed<ProjectTotal[]>(() => {
  const byKey = new Map<string, ProjectTotal>()
  for (const line of comparison.value?.lines ?? []) {
    const key = lineKey(line)
    const total = byKey.get(key) ?? { key, line, machineSeconds: 0, humanSeconds: 0, uncoveredDays: 0 }
    total.machineSeconds += line.machineSeconds
    total.humanSeconds += line.humanSeconds
    if (line.uncovered) total.uncoveredDays++
    byKey.set(key, total)
  }
  return [...byKey.values()].sort((a, b) =>
    Number(unlinked(a.line)) - Number(unlinked(b.line)) || b.machineSeconds - a.machineSeconds)
})

const periodMachine = computed(() => totals.value.reduce((sum, total) => sum + total.machineSeconds, 0))
const periodHuman = computed(() => totals.value.reduce((sum, total) => sum + total.humanSeconds, 0))

/** Giorni dal più recente; dentro il giorno l'ordine del servizio (progetti, poi cartelle da abbinare). */
const days = computed<DayGroup[]>(() => {
  const byDate = new Map<string, DayGroup>()
  for (const line of comparison.value?.lines ?? []) {
    const day = byDate.get(line.date) ?? { date: line.date, lines: [], machineSeconds: 0, humanSeconds: 0 }
    day.lines.push(line)
    day.machineSeconds += line.machineSeconds
    day.humanSeconds += line.humanSeconds
    byDate.set(line.date, day)
  }
  return [...byDate.values()].sort((a, b) => b.date.localeCompare(a.date))
})

// Le riletture possono sovrapporsi (cambio di filtro, avviso del servizio): vale solo l'ultima risposta.
let loadRequest = 0
async function load(): Promise<void> {
  const { from, to } = range.value
  if (!from || !to) return
  const current = ++loadRequest
  try {
    const [loaded, unmatched] = await Promise.all([api.machineComparison(from, to, onlyUncovered.value), api.unmatchedMachineFolders()])
    if (current !== loadRequest) return
    comparison.value = loaded
    unmatchedCount.value = unmatched.filter((folder) => !folder.temporary).length
    anomalyCount.value = unmatched.filter((folder) => folder.anomaly).length
  } catch (failure) {
    if (current === loadRequest) reportFailure(failure)
  }
}

watch([range, onlyUncovered], load)
onMounted(load)
useLiveReload(() => {
  void load()
  void loadSessions()
})

function choosePeriod(kind: PeriodKind): void {
  if (kind === 'custom' && period.value !== 'custom') {
    customFrom.value = range.value.from ?? ''
    customTo.value = range.value.to ?? ''
  }
  period.value = kind
}

/*
  Finestra delle sessioni di un giorno e gruppo. Il servizio filtra per un progetto, che può stare anche in altre cartelle:
  restano le sessioni con gli stessi progetti della riga. La cancellazione chiede una seconda pressione sullo stesso
  pulsante, come la cancellazione di una voce.
*/
const detail = ref<MachineComparisonLine | null>(null)
const sessions = ref<MachineSession[]>([])
const confirming = ref<string | null>(null)

let sessionsRequest = 0
async function loadSessions(): Promise<void> {
  const line = detail.value
  if (line === null || unlinked(line)) return
  const current = ++sessionsRequest
  const group = line.projectIds.join(',')
  try {
    const loaded = await api.machineSessions(line.date, line.date, line.projectIds[0])
    // Nel giorno si leggono in ordine di orario; il servizio le dà dalla più recente.
    if (current === sessionsRequest && detail.value === line) {
      sessions.value = loaded.filter((session) => session.projectIds.join(',') === group).sort((a, b) => a.start.localeCompare(b.start))
    }
  } catch (failure) {
    if (current === sessionsRequest) reportFailure(failure)
  }
}

function openDetail(line: MachineComparisonLine): void {
  detail.value = line
  sessions.value = []
  confirming.value = null
  void loadSessions()
}

const closeDetail = () => { detail.value = null }

/** Ora HH:mm di un orario del servizio («2026-11-19T09:30:00+01:00»), già nel fuso dell'utente. */
const clock = (instant: string) => instant.slice(11, 16)

async function deleteSession(session: MachineSession): Promise<void> {
  if (confirming.value !== session.sessionId) {
    confirming.value = session.sessionId
    return
  }
  if (!(await perform(() => api.deleteMachineSession(session.sessionId)))) return
  confirming.value = null
  await Promise.all([load(), loadSessions()])
  if (sessions.value.length === 0) closeDetail()
}

const showFolders = () => { currentPage.value = 'folders' }
</script>

<template>
  <header class="toolbar">
    <MenuButton />
    <div class="toolbar-nav">
      <h1 class="toolbar-title">{{ t('menu.pages.machine') }}</h1>
    </div>
    <div class="toolbar-tools">
      <label class="toolbar-switch"><ToggleSwitch v-model="onlyUncovered" input-id="only-uncovered" /> {{ t('machineHours.onlyUncovered') }}</label>
    </div>
  </header>

  <main class="billing">
    <section class="billing-filters" :aria-label="t('machineHours.period')">
      <div class="field billing-wide">
        <span class="billing-label">{{ t('machineHours.period') }}</span>
        <div class="billing-chips">
          <button
            v-for="option in periodOptions"
            :key="option"
            type="button"
            class="billing-chip"
            :class="{ on: period === option }"
            :aria-pressed="period === option"
            @click="choosePeriod(option)"
          >{{ t(`machineHours.periods.${option}`) }}</button>
          <template v-if="period === 'custom'">
            <InputText id="machine-from" v-model="customFrom" type="date" size="small" :aria-label="t('machineHours.fromDay')" />
            <InputText id="machine-to" v-model="customTo" type="date" size="small" :aria-label="t('machineHours.toDay')" />
          </template>
          <span v-else class="billing-range" data-range>{{ rangeLabel }}</span>
        </div>
      </div>
    </section>

    <I18nT keypath="machineHours.note" tag="p" scope="global" class="billing-note muted">
      <template #flag><span class="machine-flag">{{ t('machineHours.uncovered') }}</span></template>
      <template #minutes>{{ comparison?.minimumMinutes ?? 15 }}</template>
    </I18nT>
    <p v-if="unmatchedCount > 0" class="machine-unmatched" data-unmatched>
      {{ t('machineHours.unmatched', unmatchedCount) }}
      <button type="button" class="link" @click="showFolders">{{ t('machineHours.linkFolders') }}</button>
    </p>
    <p v-if="anomalyCount > 0" class="machine-unmatched machine-anomaly" data-anomaly>
      {{ t('machineHours.anomaly', anomalyCount) }}
      <button type="button" class="link" @click="showFolders">{{ t('machineHours.seeFolders') }}</button>
    </p>

    <section class="billing-result" aria-labelledby="machine-totals-title">
      <h2 id="machine-totals-title" class="billing-heading">{{ t('machineHours.totalsTitle') }}</h2>
      <table class="catalog-table billing-table stack-table">
        <thead>
          <tr>
            <th>{{ t('machineHours.project') }}</th><th class="number">{{ t('machineHours.machine') }}</th>
            <th class="number">{{ t('machineHours.human') }}</th><th class="number">{{ t('machineHours.uncoveredDays') }}</th>
          </tr>
        </thead>
        <tbody>
          <tr v-for="total in totals" :key="total.key" :data-total="total.line.projectName ?? total.line.folder">
            <td class="billing-name">
              <b v-if="!unlinked(total.line)">{{ projectLabel(total.line) }}</b>
              <template v-else><span class="machine-folder">{{ total.line.folder }}</span> <span class="muted">{{ folderState(total.line) }}</span></template>
            </td>
            <td class="number" :data-label="t('machineHours.machine')" data-machine>{{ formatDuration(total.machineSeconds) }}</td>
            <td class="number" :data-label="t('machineHours.human')" data-human>{{ unlinked(total.line) ? '—' : formatDuration(total.humanSeconds) }}</td>
            <td class="number" :data-label="t('machineHours.uncoveredDays')" data-uncovered-days>{{ total.uncoveredDays || '—' }}</td>
          </tr>
        </tbody>
        <tbody v-if="totals.length > 0">
          <tr class="billing-client">
            <td>{{ t('machineHours.total') }}</td>
            <td class="number" :data-label="t('machineHours.machine')" data-period-machine>{{ formatDuration(periodMachine) }}</td>
            <td class="number" :data-label="t('machineHours.human')" data-period-human>{{ formatDuration(periodHuman) }}</td>
            <td class="number" :data-label="t('machineHours.uncoveredDays')">{{ totals.reduce((sum, total) => sum + total.uncoveredDays, 0) || '—' }}</td>
          </tr>
        </tbody>
        <tbody v-if="comparison && totals.length === 0">
          <tr><td colspan="4" class="billing-empty">{{ onlyUncovered ? t('machineHours.emptyUncovered') : t('machineHours.empty') }}</td></tr>
        </tbody>
      </table>
    </section>

    <section v-if="days.length > 0" class="billing-result" aria-labelledby="machine-days-title">
      <h2 id="machine-days-title" class="billing-heading">{{ t('machineHours.byDayTitle') }}</h2>
      <table class="catalog-table billing-table stack-table">
        <thead>
          <tr>
            <th>{{ t('machineHours.project') }}</th><th class="number">{{ t('machineHours.sessions') }}</th>
            <th class="number">{{ t('machineHours.machine') }}</th><th class="number">{{ t('machineHours.human') }}</th>
          </tr>
        </thead>
        <tbody v-for="day in days" :key="day.date" :data-day="day.date">
          <tr class="billing-client">
            <td class="machine-day">{{ dayLabel(day.date) }}</td>
            <td class="number machine-day-filler" />
            <td class="number" :data-label="t('machineHours.machine')">{{ formatDuration(day.machineSeconds) }}</td>
            <td class="number" :data-label="t('machineHours.human')">{{ formatDuration(day.humanSeconds) }}</td>
          </tr>
          <tr
            v-for="line in day.lines"
            :key="lineKey(line)"
            :class="{ 'machine-uncovered': line.uncovered }"
            :data-line="line.projectName ?? line.folder"
            :data-uncovered="line.uncovered || undefined"
          >
            <td class="billing-name">
              <template v-if="!unlinked(line)">
                <button v-if="line.sessions > 0" type="button" class="link" :title="t('machineHours.sessionsOf', { project: line.projectName })" @click="openDetail(line)">{{ projectLabel(line) }}</button>
                <span v-else>{{ projectLabel(line) }}</span>
                <span v-if="line.uncovered" class="machine-flag">{{ t('machineHours.uncovered') }}</span>
                <span v-if="line.dismissed" class="muted machine-dismissed" data-dismissed>{{ t('machineHours.dismissed') }}</span>
              </template>
              <template v-else><span class="machine-folder">{{ line.folder }}</span> <span class="muted">{{ folderState(line) }}</span></template>
            </td>
            <td class="number" :data-label="t('machineHours.sessions')" data-sessions>{{ line.sessions || '—' }}</td>
            <td class="number" :data-label="t('machineHours.machine')" data-machine>{{ line.machineSeconds ? formatDuration(line.machineSeconds) : '—' }}</td>
            <td class="number" :data-label="t('machineHours.human')" data-human>{{ unlinked(line) ? '—' : formatDuration(line.humanSeconds) }}</td>
          </tr>
        </tbody>
      </table>
    </section>
  </main>

  <Dialog :visible="detail !== null" modal :header="t('machineHours.dialogTitle')" class="entry-dialog" :draggable="false" @update:visible="closeDetail">
    <div v-if="detail" class="dialog-form" data-sessions>
      <p class="muted machine-detail-title">{{ projectLabel(detail) }}, {{ formatLongDay(`${detail.date}T12:00:00Z`) }}</p>
      <table class="catalog-table stack-table">
        <thead><tr><th>{{ t('machineHours.time') }}</th><th class="number">{{ t('machineHours.hours') }}</th><th>{{ t('machineHours.branch') }}</th><th /></tr></thead>
        <tbody>
          <tr v-for="session in sessions" :key="session.sessionId" :data-session="session.sessionId">
            <td :data-label="t('machineHours.time')">
              {{ clock(session.start) }}–{{ clock(session.end) }}
              <span v-if="session.intervals.length > 1" class="muted">{{ t('machineHours.intervals', { n: session.intervals.length }) }}</span>
            </td>
            <td class="number" :data-label="t('machineHours.hours')">{{ formatDuration(session.seconds) }}</td>
            <td :data-label="t('machineHours.branch')"><span v-if="session.gitBranch" class="machine-branch">{{ session.gitBranch }}</span><span v-else class="muted">{{ t('machineHours.noBranch') }}</span></td>
            <td class="actions">
              <Button
                :label="confirming === session.sessionId ? t('machineHours.confirmDelete') : t('machineHours.delete')"
                :severity="confirming === session.sessionId ? 'danger' : 'secondary'"
                text
                size="small"
                :disabled="busy"
                @click="deleteSession(session)"
              />
            </td>
          </tr>
        </tbody>
      </table>
      <p class="field-hint">{{ t('machineHours.deleteHint') }}</p>
    </div>
    <template #footer>
      <Button :label="t('common.close')" text severity="secondary" @click="closeDetail" />
    </template>
  </Dialog>
</template>
