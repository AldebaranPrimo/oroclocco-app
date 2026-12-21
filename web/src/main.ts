// Avvio dell'interfaccia: lingua (vue-i18n, i18n.ts), tema di OpenVue con i colori del logo, sempre in versione scura,
// servizio degli avvisi e connessione agli avvisi del servizio per l'interfaccia dal vivo. L'interfaccia si mostra dopo
// aver letto le impostazioni (lingua, Paese, fuso), così compare subito nella lingua scelta; se il servizio non risponde
// compare comunque, in italiano.
import { createApp } from 'vue'
import OpenVue from 'openvue/config'
import ToastService from 'openvue/toastservice'
import { definePreset } from '@openvue/themes'
import Aura from '@openvue/themes/aura'
import App from './App.vue'
import { bindOpenVue, i18n, loadSettings, openVueTexts } from './i18n'
import { startLiveUpdates } from './live'
import './styles.css'

const OroPreset = definePreset(Aura, {
  semantic: {
    primary: {
      50: '#fff8e6', 100: '#feeec2', 200: '#fbdd8b', 300: '#f5c955', 400: '#eeb838', 500: '#e8ab25',
      600: '#c98a12', 700: '#a0690d', 800: '#7a4f0e', 900: '#5c3c0f', 950: '#3a2507',
    },
    colorScheme: {
      dark: {
        surface: {
          0: '#ffffff', 50: '#eef0f4', 100: '#d9dde6', 200: '#b9c0cf', 300: '#98a1b5', 400: '#7a849b', 500: '#5f6980',
          600: '#495268', 700: '#363e51', 800: '#272e3e', 900: '#1e2430', 950: '#161a24',
        },
      },
    },
  },
})

const app = createApp(App)
  .use(i18n)
  .use(OpenVue, { theme: { preset: OroPreset, options: { darkModeSelector: '.oro-scuro' } }, locale: openVueTexts() })
  .use(ToastService)
bindOpenVue(app.config.globalProperties.$primevue.config)

void loadSettings().finally(() => {
  app.mount('#app')
  startLiveUpdates()
})
