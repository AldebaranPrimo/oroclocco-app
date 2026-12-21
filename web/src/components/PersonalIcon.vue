<!--
  Casetta che segna i progetti personali, cioè quelli di un cliente segnato «Cliente personale»: piccola, del colore del
  testo attenuato, accanto alla sigla. Unica definizione, usata da calendario, tendine, clienti, progetti ed esportazione.
  Porta data-personal, su cui si appoggiano le prove nel browser.
  Props: label, il testo per il lettore di schermo e per il suggerimento al passaggio del mouse (di norma «Progetto
  personale», nella lingua scelta: projects.personalProject nei file delle lingue).
-->
<script setup lang="ts">
import { useI18n } from 'vue-i18n'

const { label } = defineProps<{ label?: string }>()
const { t } = useI18n()
</script>

<template>
  <svg class="personal-icon" viewBox="0 0 12 12" role="img" :aria-label="label ?? t('projects.personalProject')" data-personal>
    <title>{{ label ?? t('projects.personalProject') }}</title>
    <path d="M6 1 .5 5.5l.8.9.7-.6V11h3V8h2v3h3V5.8l.7.6.8-.9z" fill="currentColor" />
  </svg>
</template>
