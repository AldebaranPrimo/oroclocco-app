<!--
  Grafichino delle ore delle otto settimane di un progetto, nelle viste Elenco e Fasi della pagina «Progetti»: otto
  barrette dal fondo in oro, alte in proporzione a max (la scala comune della vista, così si confrontano i progetti); una
  settimana a zero è un trattino, l'ultima, in corso, è più tenue. Il suggerimento elenca le ore settimana per settimana,
  con il testo in locales/<lingua>/chart.json (voce «weekBars», una per fonte delle ore).
  Props: hours, le ore decimali per settimana dalla più vecchia; weeks, i lunedì delle settimane (AAAA-MM-GG); max, la
  scala; source, la fonte delle ore, scritta nel suggerimento.
-->
<script setup lang="ts">
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'
import { formatHours, formatShortDay, type HoursSource } from '../overview'

const props = defineProps<{ hours: number[]; weeks: string[]; max: number; source: HoursSource }>()

const { t } = useI18n()

const HEIGHT = 16
const bars = computed(() => props.hours.map((value, index) => {
  const height = value > 0 ? Math.max(1.5, (value / Math.max(props.max, 0.01)) * HEIGHT) : 1
  return { x: index * 10 + 1.5, y: HEIGHT - height, height, zero: value <= 0, partial: index === props.hours.length - 1 }
}))
const label = computed(() => t(`chart.weekBars.${props.source}`, {
  weeks: props.hours.map((value, index) => `${formatShortDay(props.weeks[index] ?? '')} ${formatHours(value)}`).join(', '),
}))
</script>

<template>
  <svg class="hours-bars" viewBox="0 0 80 16" preserveAspectRatio="none" role="img" :aria-label="label">
    <title>{{ label }}</title>
    <rect
      v-for="(bar, index) in bars"
      :key="index"
      :x="bar.x"
      :y="bar.y"
      width="7"
      :height="bar.height"
      :class="{ 'hours-bar-zero': bar.zero, 'hours-bar-partial': bar.partial && !bar.zero }"
    />
  </svg>
</template>
