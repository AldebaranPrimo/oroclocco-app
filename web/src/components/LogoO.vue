<!--
  Ultima lettera del logo, la «O con le gambette» con le due linee di corsa alla sua sinistra, ricopiata da
  docs/logo/oroclocco-logo-scuro.svg (che resta il disegno di riferimento). Usa la stessa area del logo intero
  (viewBox 760 × 190), così, sovrapposta alle sole lettere (AppMenu.vue) con la stessa misura, ricompone il logo al
  pixel; il pulsante della barra (MenuButton.vue) la mostra spostata a sinistra, sopra di sé, a menu chiuso.
  Solo decorazione: il nome lo danno il pulsante e il logo che la contengono.
-->
<template>
  <svg viewBox="0 0 760 190" aria-hidden="true">
    <g transform="rotate(10 700 118)">
      <circle cx="700" cy="112" r="32" fill="#e8ab25" stroke="#fff4d6" stroke-width="16" />
      <path d="M700 112 V92 M700 112 L716 122" fill="none" stroke="#2a1b0a" stroke-width="6" stroke-linecap="round" />
      <path d="M686 150 L674 166 L656 168 M716 150 L728 168 L748 166" fill="none" stroke="#fff4d6" stroke-width="10" stroke-linecap="round" stroke-linejoin="round" />
    </g>
    <path d="M640 96 H656 M636 122 H652" stroke="#fff4d6" stroke-width="7" stroke-linecap="round" opacity=".55" />
  </svg>
</template>
