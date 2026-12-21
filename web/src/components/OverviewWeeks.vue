<!--
  Vista «Settimane» della pagina «Progetti»: una mappa di calore con una riga per
  progetto e una colonna per ciascuna delle otto settimane, l'ultima in corso. Ogni cella è più piena quante più ore ha
  la settimana (fino a mezz'ora, 2, 5, 10, oltre 10), con il numero da un'ora in su; le ore sono quelle mostrate per il
  progetto (ore macchina se ce ne sono, altrimenti ore uomo, con la fonte scritta). In alto i progetti con ore nelle otto
  settimane, raggruppati per cliente con la banda del colore del cliente; sotto, dal più recente, quelli senza ore, che
  si rischia di dimenticare. I progetti fermi da più tempo si attenuano per gradi (data-fade, da 0 a 4); quello sotto il
  mouse, con il fuoco o aperto nella banda torna a colore pieno. In fondo i totali della settimana, ore macchina e ore
  uomo in due righe distinte, calcolati dal servizio.
  Sotto i 640 pixel di larghezza della vista ogni riga va su due piani: nome sopra, celle sotto.
  Props: items (overview.ts, overviewItems), weeks (lunedì delle settimane), machineTotals e humanTotals (totali per
  settimana del servizio), selectedId (progetto aperto nella banda, null se nessuno).
  Evento: select, con l'id del progetto scelto. Testi nei file delle lingue, area «overview».
-->
<script setup lang="ts">
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'
import { activityTitle, ageLabel, byRecentActivity, formatHours, formatShortDay, SOURCE_LABELS, type OverviewItem } from '../overview'
import { clientLabel, compareText } from '../shared'
import PersonalIcon from './PersonalIcon.vue'
import PhaseMark from './PhaseMark.vue'

const props = defineProps<{ items: OverviewItem[]; weeks: string[]; machineTotals: number[]; humanTotals: number[]; selectedId: number | null }>()
const emit = defineEmits<{ select: [id: number] }>()
const { t } = useI18n()

/** Progetti con ore di uno stesso cliente. */
interface ClientGroup { key: string; name: string; color: string; items: OverviewItem[]; top: number }

/** Grado di pienezza di una cella: 0 vuota, poi fino a mezz'ora, 2, 5, 10, oltre 10 ore nella settimana. */
const level = (hours: number) => (hours <= 0 ? 0 : hours <= 0.5 ? 1 : hours <= 2 ? 2 : hours <= 5 ? 3 : hours <= 10 ? 4 : 5)
const last = computed(() => props.weeks.length - 1)

/** Gruppi per cliente dei progetti con ore: dal gruppo con la settimana di progetto più ricca; dentro, dal progetto con più ore. */
const groups = computed<ClientGroup[]>(() => {
  const byClient = new Map<string, ClientGroup>()
  for (const item of props.items.filter((candidate) => candidate.total > 0)) {
    const key = String(item.line.clientId ?? 'none')
    const group = byClient.get(key) ?? { key, name: clientLabel(item.line.clientName), color: item.clientColor, items: [], top: 0 }
    group.items.push(item)
    group.top = Math.max(group.top, item.total)
    byClient.set(key, group)
  }
  const list = [...byClient.values()]
  list.forEach((group) => group.items.sort((a, b) => b.total - a.total || byRecentActivity(a, b)))
  return list.sort((a, b) => b.top - a.top || compareText(a.name, b.name))
})

/** Progetti senza ore nelle otto settimane, dal più recente. */
const dormant = computed(() => props.items.filter((item) => item.total === 0).sort(byRecentActivity))

const weekTitle = (index: number) =>
  t(index === last.value ? 'overview.weeks.currentWeekTitle' : 'overview.weeks.weekTitle', { day: formatShortDay(props.weeks[index]) })
const cellTitle = (item: OverviewItem, index: number) =>
  t('overview.weeks.cellTitle', { week: weekTitle(index), hours: formatHours(item.hours[index] ?? 0), source: SOURCE_LABELS[item.source] })
/** Suggerimento delle ore condivise: i progetti con le stesse ore macchina, perché la cartella è la stessa. */
const sharedTitle = (item: OverviewItem) =>
  t('overview.weeks.sharedTitle', { names: item.line.machineSharedWith.map((other) => other.name).join(', ') })
const sum = (values: number[]) => values.reduce((total, value) => total + value, 0)
</script>

<template>
  <div class="weeks">
    <div class="weeks-map" data-overview-weeks>
      <div class="weeks-row weeks-head" aria-hidden="true">
        <span class="weeks-name">{{ t('overview.weeks.project') }}</span>
        <span class="weeks-cells">
          <span v-for="(week, index) in weeks" :key="week" :class="{ 'weeks-now': index === last }">
            {{ formatShortDay(week) }}<small v-if="index === last">{{ t('overview.weeks.current') }}</small>
          </span>
        </span>
        <span class="weeks-num">{{ t('overview.weeks.total') }}</span>
        <span class="weeks-num">{{ t('overview.weeks.lastTime') }}</span>
      </div>

      <template v-for="group in groups" :key="group.key">
        <div class="weeks-client" :style="{ '--band': group.color }"><b>{{ group.name }}</b> <span>{{ t('overview.projectCount', group.items.length) }}</span></div>
        <div
          v-for="item in group.items"
          :key="item.line.id"
          class="weeks-row weeks-project"
          :class="{ selected: item.line.id === selectedId }"
          :style="{ '--band': item.clientColor }"
          role="button"
          tabindex="0"
          :aria-label="t('overview.details', { title: item.title })"
          :data-overview-project="item.line.name"
          :data-fade="item.fade"
          @click="emit('select', item.line.id)"
          @keydown.enter.prevent="emit('select', item.line.id)"
          @keydown.space.prevent="emit('select', item.line.id)"
        >
          <span class="weeks-name">
            <span class="weeks-title"><span>{{ item.title }}</span><PersonalIcon v-if="item.line.clientPersonal" /></span>
            <span class="weeks-meta">
              <PhaseMark :phase="item.phase" />
              <span v-if="item.line.fullName">{{ item.line.name }}</span>
              <span v-if="item.line.machineSharedWith.length" class="weeks-shared" :title="sharedTitle(item)">{{ t('overview.weeks.shared') }}</span>
            </span>
          </span>
          <span class="weeks-cells">
            <span
              v-for="(hours, index) in item.hours"
              :key="index"
              class="weeks-cell"
              :class="[`level-${level(hours)}`, { 'weeks-now': index === last }]"
              :title="cellTitle(item, index)"
            >{{ hours >= 1 ? formatHours(hours) : '' }}</span>
          </span>
          <span class="weeks-num weeks-total"><span data-total>{{ formatHours(item.total) }}</span><small data-source>{{ SOURCE_LABELS[item.source] }}</small></span>
          <span class="weeks-num weeks-days" :class="{ stale: item.stale }" :title="activityTitle(item)" data-days>{{ ageLabel(item.days) }}</span>
        </div>
      </template>

      <template v-if="dormant.length">
        <div class="weeks-dormant">
          {{ t('overview.weeks.dormant', { n: dormant.length }) }}
          <span>{{ t('overview.weeks.dormantHint') }}</span>
        </div>
        <div
          v-for="item in dormant"
          :key="item.line.id"
          class="weeks-row weeks-project"
          :class="{ selected: item.line.id === selectedId }"
          :style="{ '--band': item.clientColor }"
          role="button"
          tabindex="0"
          :aria-label="t('overview.details', { title: item.title })"
          :data-overview-project="item.line.name"
          :data-fade="item.fade"
          @click="emit('select', item.line.id)"
          @keydown.enter.prevent="emit('select', item.line.id)"
          @keydown.space.prevent="emit('select', item.line.id)"
        >
          <span class="weeks-name">
            <span class="weeks-title"><span>{{ item.title }}</span><PersonalIcon v-if="item.line.clientPersonal" /></span>
            <span class="weeks-meta">
              <PhaseMark :phase="item.phase" />
              <span>{{ clientLabel(item.line.clientName) }}</span>
              <span v-if="item.line.fullName">{{ item.line.name }}</span>
            </span>
          </span>
          <span class="weeks-cells">
            <span v-for="(week, index) in weeks" :key="week" class="weeks-cell level-0" :class="{ 'weeks-now': index === last }" />
          </span>
          <span class="weeks-num weeks-total weeks-zero"><span data-total>0:00</span></span>
          <span class="weeks-num weeks-days" :class="{ stale: item.stale }" :title="activityTitle(item)" data-days>{{ ageLabel(item.days) }}</span>
        </div>
      </template>

      <p v-if="items.length === 0" class="overview-empty">{{ t('overview.empty') }}</p>

      <div class="weeks-row weeks-foot" data-weeks-total="machine">
        <span class="weeks-name">{{ t('overview.weeks.machineTotals') }}</span>
        <span class="weeks-cells">
          <span v-for="(hours, index) in machineTotals" :key="index" class="weeks-cell" :class="{ 'weeks-zero': hours === 0 }" :title="weekTitle(index)">{{ formatHours(hours) }}</span>
        </span>
        <span class="weeks-num weeks-total">{{ formatHours(sum(machineTotals)) }}</span>
        <span class="weeks-num" />
      </div>
      <div class="weeks-row weeks-foot" data-weeks-total="human">
        <span class="weeks-name">{{ t('overview.weeks.humanTotals') }}</span>
        <span class="weeks-cells">
          <span v-for="(hours, index) in humanTotals" :key="index" class="weeks-cell" :class="{ 'weeks-zero': hours === 0 }" :title="weekTitle(index)">{{ formatHours(hours) }}</span>
        </span>
        <span class="weeks-num weeks-total">{{ formatHours(sum(humanTotals)) }}</span>
        <span class="weeks-num" />
      </div>
    </div>
  </div>
</template>
