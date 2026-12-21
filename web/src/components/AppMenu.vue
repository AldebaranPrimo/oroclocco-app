<!--
  Menu laterale dell'applicazione, una colonna a sinistra alta quanto la finestra: in alto il logo, poi le pagine con
  quella mostrata evidenziata, le impostazioni della pagina mostrata (usePageSettings in menu.ts) con il segno di spunta
  per le voci attive, l'interruttore degli avvisi del sistema (alerts.ts) e in fondo il numero della versione.
  Attivando gli avvisi il browser chiede il permesso; sull'indirizzo http il browser non li concede e la voce resta
  spenta con la spiegazione.
  Sullo schermo largo il menu aperto stringe la pagina accanto; sullo schermo stretto si apre sopra la pagina, con uno
  sfondo che lo chiude al tocco, e si chiude da solo dopo la scelta di una pagina. Si apre e si chiude con il pulsante
  nella barra di ogni pagina (MenuButton.vue); lo stato è in menu.ts.
  Apertura animata: la colonna si allarga mentre la «O con le gambette», partita dal pulsante della barra, corre a destra
  fino al suo posto in fondo al logo e scopre dietro di sé le lettere; in chiusura il contrario. Il logo è diviso in due
  strati della stessa misura: le lettere qui sotto (copiate da docs/logo/oroclocco-logo-scuro.svg, senza l'ultima) e la
  O (LogoO.vue). Tempi, spostamenti e ritagli sono tutti in styles.css, come transizioni CSS che partono insieme dal
  cambio della classe app-menu-open; con la riduzione del movimento chiesta dal sistema non c'è animazione.
  Tutti i testi vengono dall'area «menu» dei file delle lingue e seguono un cambio di lingua.
  Props: page, la pagina mostrata.
  Evento: navigate, con la pagina scelta.
-->
<script setup lang="ts">
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'
import Menu from 'openvue/menu'
import { useToast } from 'openvue/usetoast'
import { alertsEnabled, alertsSupported, DAY_ALERT_TIME, setAlertsEnabled, TIMER_ALERT_HOURS } from '../alerts'
import { appVersion } from '../live'
import { menuOpen, narrowScreen, pageSettings, setMenuOpen, type AppMenuItem, type AppPage } from '../menu'
import LogoO from './LogoO.vue'

const { t } = useI18n()

// Per esteso, perché «sviluppo» da solo si leggeva come il nome dell'ambiente: «Versione sviluppo», «Versione 10».
// «sviluppo» è il numero di riserva della compilazione fuori dall'immagine (vite.config.ts), non una parola da tradurre.
const versionLabel = computed(() => (appVersion === 'sviluppo' ? t('menu.versionDevelopment') : t('menu.version', { version: appVersion })))

const props = defineProps<{ page: AppPage }>()
const emit = defineEmits<{ navigate: [page: AppPage] }>()

// Pagine nell'ordine del menu; il nome di ognuna è menu.pages.<pagina>.
const pages: AppPage[] = ['calendar', 'overview', 'diary', 'export', 'invoices', 'machine', 'folders', 'projects', 'clients', 'settings']

const toast = useToast()

async function toggleAlerts(): Promise<void> {
  const state = await setAlertsEnabled(!alertsEnabled.value)
  if (state === 'on') {
    toast.add({
      severity: 'success',
      summary: t('menu.alertsOnTitle'),
      detail: t('menu.alertsOnDetail', { hours: TIMER_ALERT_HOURS, time: DAY_ALERT_TIME }),
      life: 8000,
    })
  } else if (state === 'denied') {
    toast.add({
      severity: 'warn',
      summary: t('menu.alertsDeniedTitle'),
      detail: t('menu.alertsDeniedDetail'),
      life: 8000,
    })
  }
}

/** Passa alla pagina scelta; sullo schermo stretto il menu, che la copre, si chiude. */
function navigate(page: AppPage): void {
  emit('navigate', page)
  if (narrowScreen.value) setMenuOpen(false)
}

const alertsItem = computed<AppMenuItem>(() => (alertsSupported
  ? { label: t('menu.showAlerts'), checked: alertsEnabled.value, command: () => void toggleAlerts() }
  : { label: t('menu.alertsNeedHttps'), disabled: true }))

const model = computed<AppMenuItem[]>(() => [
  { label: t('menu.pagesGroup'), items: pages.map((page) => ({ label: t(`menu.pages.${page}`), current: page === props.page, command: () => navigate(page) })) },
  ...pageSettings.value,
  { label: t('menu.alertsGroup'), items: [alertsItem.value] },
])
</script>

<template>
  <Transition name="menu-fade">
    <div v-if="narrowScreen && menuOpen" class="app-menu-backdrop" aria-hidden="true" data-menu-backdrop @click="setMenuOpen(false)" />
  </Transition>
  <aside id="app-menu" class="app-menu" :class="{ 'app-menu-open': menuOpen }" :aria-label="t('menu.label')" data-app-menu>
    <div class="app-brand" role="img" aria-label="oroclocco" data-brand>
      <svg class="logo-layer app-brand-letters" viewBox="0 0 760 190" aria-hidden="true">
        <g fill="#e8ab25" stroke="#fff4d6" stroke-width="16">
          <circle cx="44" cy="118" r="32" /><circle cx="200" cy="118" r="32" /><circle cx="414" cy="118" r="32" />
        </g>
        <g fill="none" stroke="#2a1b0a" stroke-width="6" stroke-linecap="round" stroke-linejoin="round">
          <path d="M44 118 V98 M44 118 H26" /><path d="M200 118 V98 M200 118 L214 128" /><path d="M414 118 L400 106 M414 118 L430 108" />
        </g>
        <g fill="none" stroke="#fff4d6" stroke-width="16" stroke-linecap="round" stroke-linejoin="round">
          <path d="M106 150 V90 M106 116 Q110 90 140 90" />
          <path d="M317 96 A32 32 0 1 0 317 140" />
          <path d="M352 36 V150" />
          <path d="M531 96 A32 32 0 1 0 531 140" />
          <path d="M619 96 A32 32 0 1 0 619 140" />
        </g>
      </svg>
      <LogoO class="logo-layer app-brand-o" data-brand-o />
    </div>
    <!-- Contenuto a larghezza fissa dentro un riquadro che si allarga con la colonna: si scopre senza andare a capo. -->
    <div class="app-menu-body">
      <div class="app-menu-content">
        <Menu :model="model" class="app-menu-list">
          <template #item="{ item, props: itemProps }">
            <a class="menu-link" :class="{ 'menu-link-current': item.current }" :aria-current="item.current ? 'page' : undefined" v-bind="itemProps.action">
              <span class="menu-check" aria-hidden="true">{{ item.checked ? '✓' : '' }}</span>
              <span>{{ item.label }}</span>
            </a>
          </template>
        </Menu>
        <span class="app-version" data-app-version>{{ versionLabel }}</span>
      </div>
    </div>
  </aside>
</template>
