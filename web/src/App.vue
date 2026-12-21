<!--
  Radice dell'interfaccia: a sinistra il menu laterale (AppMenu), accanto una pagina alla volta, scelta dal menu
  (calendario, progetti, diario, esportazione, ore fatturate, ore macchina, cartelle di lavoro, anagrafica progetti, clienti,
  impostazioni); la pagina mostrata sta
  in menu.ts (currentPage). Non c'è accesso da fare: il servizio gira nella rete di casa, senza password.
  Se il server è stato aggiornato dopo l'apertura della pagina, una striscia in alto, sopra menu e pagina, invita a
  ricaricarla: non lo fa da sola, per non perdere ciò che si sta compilando. Se il collegamento con il server è interrotto
  da più di 5 secondi, al suo posto c'è una striscia rossa: i dati potrebbero non essere aggiornati; sparisce da sola
  quando il collegamento torna. Le strisce stanno fuori dalle due colonne perché il logo
  del menu e la barra della pagina partano alla stessa altezza (la O del logo passa dall'uno all'altra).
  Qui partono anche i controlli del segno sull'icona e degli avvisi (alerts.ts), ripetuti a ogni modifica dei dati.
  I testi delle strisce vengono dall'area «common» dei file delle lingue.
-->
<script setup lang="ts">
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'
import { checkAlerts, startAlerts } from './alerts'
import { appVersion, serverConnected, serverVersion, useLiveReload } from './live'
import { currentPage, type AppPage } from './menu'
import Toast from 'openvue/toast'
import AppMenu from './components/AppMenu.vue'
import CalendarView from './components/CalendarView.vue'
import ClientsView from './components/ClientsView.vue'
import DiaryView from './components/DiaryView.vue'
import ExportView from './components/ExportView.vue'
import InvoicesView from './components/InvoicesView.vue'
import MachineFoldersView from './components/MachineFoldersView.vue'
import MachineHoursView from './components/MachineHoursView.vue'
import ProjectsOverviewView from './components/ProjectsOverviewView.vue'
import ProjectsView from './components/ProjectsView.vue'
import SettingsView from './components/SettingsView.vue'

const { t } = useI18n()
const page = computed(() => currentPage.value)
const navigate = (next: AppPage) => { currentPage.value = next }
const outdated = computed(() => serverVersion.value !== null && serverVersion.value !== appVersion)
const reload = () => window.location.reload()

startAlerts()
useLiveReload(() => void checkAlerts())
</script>

<template>
  <Toast position="bottom-right" />
  <div v-if="!serverConnected" class="update-bar offline-bar" role="alert" data-offline-bar>
    {{ t('common.offline') }}
    <button type="button" class="update-reload" @click="reload">{{ t('common.reload') }}</button>
  </div>
  <div v-else-if="outdated" class="update-bar" role="status" data-update-bar>
    {{ t('common.outdated', { server: serverVersion, page: appVersion }) }}
    <button type="button" class="update-reload" @click="reload">{{ t('common.reload') }}</button>
  </div>
  <div class="app-shell">
    <AppMenu :page="page" @navigate="navigate" />
    <div class="app-page">
      <CalendarView v-if="page === 'calendar'" />
      <ProjectsOverviewView v-else-if="page === 'overview'" />
      <DiaryView v-else-if="page === 'diary'" />
      <ExportView v-else-if="page === 'export'" />
      <InvoicesView v-else-if="page === 'invoices'" />
      <MachineHoursView v-else-if="page === 'machine'" />
      <MachineFoldersView v-else-if="page === 'folders'" />
      <ProjectsView v-else-if="page === 'projects'" />
      <ClientsView v-else-if="page === 'clients'" />
      <SettingsView v-else />
    </div>
  </div>
</template>
