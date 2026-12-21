<!--
  Segno della fase di un progetto nella pagina «Progetti»: un quadratino del colore della sua famiglia (prima dello
  sviluppo, in lavorazione, rilasciato, in attesa, in pausa, chiuso) e l'etichetta; «Fase da assegnare» ha il quadratino
  tratteggiato e il testo attenuato. Colori in styles.css (phase-mark).
  Props: phase, la fase con etichetta e famiglia (overview.ts, phaseInfo).
-->
<script setup lang="ts">
import type { PhaseInfo } from '../overview'

defineProps<{ phase: PhaseInfo }>()
</script>

<template>
  <span class="phase-mark" :class="`phase-${phase.family}`" :data-phase="phase.code ?? 'NONE'"><i aria-hidden="true" />{{ phase.label }}</span>
</template>
