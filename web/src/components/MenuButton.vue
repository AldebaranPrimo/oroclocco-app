<!--
  Pulsante, primo nella barra di ogni pagina, che apre e chiude il menu laterale (AppMenu.vue; stato in menu.ts).
  A menu chiuso mostra la «O con le gambette» del logo (LogoO.vue), nella stessa misura e nello stesso punto da cui la O
  del logo nel menu parte quando il menu si apre: il passaggio dall'una all'altra non si vede. A menu aperto mostra le
  tre righe, che compaiono a metà dell'apertura per non incrociare la O in corsa. Posizioni e tempi in styles.css.
  L'etichetta per i lettori di schermo viene dai file delle lingue (menu.label).
-->
<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import Button from 'openvue/button'
import { menuOpen, toggleMenu } from '../menu'
import LogoO from './LogoO.vue'

const { t } = useI18n()
</script>

<template>
  <Button
    class="menu-button"
    :class="{ 'menu-button-open': menuOpen }"
    text
    rounded
    :aria-label="t('menu.label')"
    aria-controls="app-menu"
    :aria-expanded="menuOpen"
    @click="toggleMenu"
  >
    <LogoO class="logo-layer menu-button-o" data-menu-o />
    <svg class="menu-button-bars" viewBox="0 0 18 14" aria-hidden="true" data-menu-bars><path d="M1 1h16M1 7h16M1 13h16" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" /></svg>
  </Button>
</template>
