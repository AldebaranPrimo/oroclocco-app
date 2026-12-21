// Compila il calendario dentro wwwroot del servizio, che lo serve dallo stesso indirizzo dell'API.
// In sviluppo il proxy inoltra /api e il manifest (scritto dal servizio nella lingua scelta) al servizio in esecuzione
// sulla porta 5198. Il numero di versione arriva dalla variabile OROCLOCCO_VERSION al momento della compilazione (il
// Dockerfile la passa; il vecchio nome OROCLOCCO_VERSIONE vale ancora), altrimenti vale «sviluppo».
// Le tre costanti di vue-i18n scelgono la sola Composition API, senza strumenti di sviluppo nella versione compilata.
import { defineConfig } from 'vite'
import vue from '@vitejs/plugin-vue'

export default defineConfig({
  plugins: [vue()],
  define: {
    __OROCLOCCO_VERSIONE__: JSON.stringify(process.env.OROCLOCCO_VERSION || process.env.OROCLOCCO_VERSIONE || 'sviluppo'),
    __VUE_I18N_FULL_INSTALL__: true,
    __VUE_I18N_LEGACY_API__: false,
    __INTLIFY_PROD_DEVTOOLS__: false,
  },
  build: { outDir: '../src/Oroclocco/wwwroot', emptyOutDir: true, chunkSizeWarningLimit: 2000 },
  server: { proxy: { '/api': 'http://127.0.0.1:5198', '/manifest.webmanifest': 'http://127.0.0.1:5198' }, fs: { allow: ['..'] } },
})
