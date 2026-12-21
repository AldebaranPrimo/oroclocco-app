<!--
  Vista «Elenco» della pagina «Progetti»: i progetti in ordine di ultima attività,
  dal più recente, divisi in fasce di tempo (questa settimana, nell'ultimo mese, fermi da oltre 30 giorni, mai lavorati;
  i chiusi in fondo). Ogni riga ha nome con cliente e codice, fase, il grafichino delle otto settimane con il totale e la
  fonte delle ore (ore macchina se ce ne sono, altrimenti ore uomo), quando è stato lavorato l'ultima volta, riga di stato
  e prossimo passo. La banda a sinistra ha il colore del cliente, calcolato dal servizio; il tempo in giallo segna un
  progetto con la fase aperta e fermo da oltre 30 giorni.
  Sotto i 720 pixel di larghezza della vista la riga diventa una scheda su tre righe.
  Props: items (overview.ts, overviewItems), weeks (lunedì delle settimane), selectedId (progetto aperto nella banda).
  Evento: select, con l'id del progetto scelto. Testi nei file delle lingue, area «overview».
-->
<script setup lang="ts">
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'
import { activityTitle, ageLabel, byRecentActivity, formatHours, SOURCE_LABELS, STALE_DAYS, type OverviewItem } from '../overview'
import { clientLabel } from '../shared'
import HoursBars from './HoursBars.vue'
import PersonalIcon from './PersonalIcon.vue'
import PhaseMark from './PhaseMark.vue'

const props = defineProps<{ items: OverviewItem[]; weeks: string[]; selectedId: number | null }>()
const emit = defineEmits<{ select: [id: number] }>()
const { t } = useI18n()

/** Fasce di tempo nell'ordine, con il nome nella lingua attiva; l'indice è quello di bandOf. */
const BANDS = ['thisWeek', 'lastMonth', 'stale', 'never', 'closed'] as const

/** Fascia di tempo di un progetto: i chiusi tutti in fondo, gli altri secondo l'ultima attività. */
function bandOf(item: OverviewItem): number {
  if (item.line.phase === 'CLOSED') return 4
  if (item.days === null) return 3
  if (item.line.lastActivity!.date >= props.weeks[props.weeks.length - 1]) return 0
  return item.days <= STALE_DAYS ? 1 : 2
}

/** Fasce con i loro progetti, nell'ordine; le fasce vuote non compaiono. */
const bands = computed(() => BANDS
  .map((key, index) => ({
    key,
    label: t(`overview.list.${key}`, { days: STALE_DAYS }),
    items: props.items.filter((item) => bandOf(item) === index).sort(byRecentActivity),
  }))
  .filter((band) => band.items.length > 0))

/** Scala comune dei grafichini: la settimana più alta fra i progetti mostrati. */
const scale = computed(() => Math.max(0, ...props.items.flatMap((item) => item.hours)))
</script>

<template>
  <div class="list-wrap">
    <ul class="list" data-overview-list>
      <template v-for="band in bands" :key="band.key">
        <li class="list-divider"><span>{{ band.label }}</span><span class="muted">{{ band.items.length }}</span></li>
        <li
          v-for="item in band.items"
          :key="item.line.id"
          class="list-row"
          :class="{ selected: item.line.id === selectedId }"
          :style="{ '--band': item.clientColor }"
        >
          <button type="button" class="list-head" :data-overview-project="item.line.name" :aria-label="t('overview.details', { title: item.title })" @click="emit('select', item.line.id)">
            <span class="list-name">
              <span class="list-title"><span>{{ item.title }}</span><PersonalIcon v-if="item.line.clientPersonal" /></span>
              <span class="list-sub">{{ clientLabel(item.line.clientName) }}<template v-if="item.line.fullName"> · {{ item.line.name }}</template></span>
            </span>
            <span class="list-phase"><PhaseMark :phase="item.phase" /></span>
            <span class="list-hours">
              <HoursBars :hours="item.hours" :weeks="weeks" :max="scale" :source="item.source" />
              <span class="list-total" :class="{ zero: item.total === 0 }" data-total>{{ formatHours(item.total) }}</span>
              <span class="list-source" data-source>{{ SOURCE_LABELS[item.source] }}</span>
            </span>
            <span class="list-when" :class="{ stale: item.stale }" :title="activityTitle(item)" data-days>{{ ageLabel(item.days) }}</span>
            <span class="list-status">
              <span class="list-status-text" :class="{ muted: !item.line.statusText }">{{ item.line.statusText || '—' }}</span>
              <span v-if="item.line.nextStep" class="list-next">→ {{ item.line.nextStep }}</span>
            </span>
          </button>
        </li>
      </template>
      <li v-if="items.length === 0" class="overview-empty">{{ t('overview.empty') }}</li>
    </ul>
  </div>
</template>
