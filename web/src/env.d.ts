// Tipi dei file importati da Vite: i componenti Vue e le immagini SVG del logo.
/// <reference types="vite/client" />

/** Numero della versione con cui è stata compilata la pagina, sostituito da Vite (vite.config.ts); «sviluppo» fuori dall'immagine. */
declare const __OROCLOCCO_VERSIONE__: string

declare module '*.vue' {
  import type { DefineComponent } from 'vue'
  const component: DefineComponent<object, object, unknown>
  export default component
}
