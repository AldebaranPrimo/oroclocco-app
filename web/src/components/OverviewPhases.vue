<!--
  Vista «Fasi» della pagina «Progetti»: una colonna per ciascuna delle undici fasi
  più «Fase da assegnare», in tre fasce: il percorso dall'idea al rilascio, su tutta la larghezza; sotto, affiancati, i
  fermi (in attesa del cliente, in pausa) e ciò che sta fuori dal percorso (chiuso, fase da assegnare). Una colonna vuota
  resta una striscia stretta con il nome in verticale; le colonne affollate prendono più spazio. Ogni progetto è una
  tessera con nome, cliente e codice, il grafichino delle otto settimane (scala comune) con il totale e quando è stato
  lavorato l'ultima volta, dal più recente. La fase si cambia dalla banda di dettaglio, non trascinando le tessere.
  Sotto i 900 pixel di larghezza della vista le colonne si impilano.
  Props: items (overview.ts, overviewItems), weeks (lunedì delle settimane), selectedId (progetto aperto nella banda).
  Evento: select, con l'id del progetto scelto. Testi nei file delle lingue, area «overview».
-->
<script setup lang="ts">
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'
import { activityTitle, ageLabel, byRecentActivity, formatHours, NO_PHASE, PHASES, SOURCE_LABELS, type OverviewItem, type PhaseInfo } from '../overview'
import { clientLabel } from '../shared'
import HoursBars from './HoursBars.vue'
import PersonalIcon from './PersonalIcon.vue'

const props = defineProps<{ items: OverviewItem[]; weeks: string[]; selectedId: number | null }>()
const emit = defineEmits<{ select: [id: number] }>()
const { t } = useI18n()

/** Una colonna: la fase e i suoi progetti, dal più recente. */
interface PhaseColumn { phase: PhaseInfo; items: OverviewItem[] }

/** Parti di larghezza di una colonna: da 1 a 3 secondo le tessere (perUnit per parte), 0 se è vuota e resta una striscia. */
const weight = (column: PhaseColumn, perUnit: number) =>
  (column.items.length === 0 ? 0 : Math.min(3, Math.max(1, Math.ceil(column.items.length / perUnit))))

/**
 * Le tre fasce con titolo, colonne della griglia (striscia di 44 px per una colonna vuota) e spazio nella riga: il percorso
 * la occupa tutta, le altre due si dividono la seconda in proporzione alle loro colonne piene.
 */
const bands = computed(() => [
  { key: 'path', title: t('overview.phaseBands.path'), perUnit: 9 },
  { key: 'still', title: t('overview.phaseBands.still'), perUnit: 6 },
  { key: 'end', title: t('overview.phaseBands.end'), perUnit: 6 },
].map((band) => {
  const columns: PhaseColumn[] = [...PHASES, NO_PHASE]
    .filter((phase) => phase.band === band.key)
    .map((phase) => ({ phase, items: props.items.filter((item) => item.phase.code === phase.code).sort(byRecentActivity) }))
  const parts = columns.reduce((total, column) => total + weight(column, band.perUnit), 0)
  return {
    ...band,
    columns,
    tracks: columns.map((column) => (weight(column, band.perUnit) === 0 ? '44px' : `minmax(0, ${weight(column, band.perUnit)}fr)`)).join(' '),
    flex: band.key === 'path' ? '1 0 100%' : parts === 0 ? '0 0 auto' : `${parts} 1 0`,
  }
}))

/** Scala comune dei grafichini: la settimana più alta fra i progetti mostrati. */
const scale = computed(() => Math.max(0, ...props.items.flatMap((item) => item.hours)))
</script>

<template>
  <div class="phases" data-overview-phases>
    <div class="phases-bands">
      <section v-for="band in bands" :key="band.key" class="phases-band" :style="{ flex: band.flex }" :aria-label="band.title">
        <h2 class="phases-band-title">{{ band.title }}<span class="phases-rule" aria-hidden="true" /></h2>
        <div class="phases-grid" :style="{ gridTemplateColumns: band.tracks }">
          <section
            v-for="column in band.columns"
            :key="column.phase.code ?? 'NONE'"
            class="phases-column"
            :class="[`phases-${band.key}`, { 'phases-empty': column.items.length === 0 }]"
            :aria-label="column.phase.label"
            :data-phase-column="column.phase.code ?? 'NONE'"
          >
            <h3 class="phases-head"><span class="phases-name">{{ column.phase.label }}</span><span class="phases-count">{{ column.items.length }}</span></h3>
            <div v-if="column.items.length" class="phases-body">
              <button
                v-for="item in column.items"
                :key="item.line.id"
                type="button"
                class="phases-tile"
                :class="{ selected: item.line.id === selectedId }"
                :style="{ '--band': item.clientColor }"
                :data-overview-project="item.line.name"
                @click="emit('select', item.line.id)"
              >
                <span class="phases-title">{{ item.title }}<PersonalIcon v-if="item.line.clientPersonal" /></span>
                <span class="phases-meta">{{ clientLabel(item.line.clientName) }}<template v-if="item.line.fullName"> · {{ item.line.name }}</template></span>
                <span class="phases-hours" :title="SOURCE_LABELS[item.source]">
                  <HoursBars :hours="item.hours" :weeks="weeks" :max="scale" :source="item.source" />
                  <span class="phases-total" :class="{ zero: item.total === 0 }">{{ formatHours(item.total) }}</span>
                </span>
                <span class="phases-when" :class="{ stale: item.stale }" :title="activityTitle(item)">{{ ageLabel(item.days) }}</span>
              </button>
            </div>
          </section>
        </div>
      </section>
    </div>
  </div>
</template>
