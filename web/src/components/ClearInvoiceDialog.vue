<!--
  Finestra di conferma per annullare una fatturazione: dice in parole semplici cosa succede e offre due scelte.
  «Lascia com'è» è la scelta proposta (ha il fuoco all'apertura) e lascia tutto com'è, come Esc e la chiusura della
  finestra; solo «Annulla fatturazione» procede. La usano la pagina «Ore fatturate», per un conteggio, e la finestra di
  una voce fatturata. Titolo e pulsanti vengono dai file delle lingue (entry.clearInvoice).
  Props: visible, busy (azione in corso: la finestra resta aperta e il pulsante gira), message (l'avviso da mostrare,
  già nella lingua dell'interfaccia).
  Eventi: confirm (annullare la fatturazione), close (lasciare com'è).
-->
<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import Button from 'openvue/button'
import Dialog from 'openvue/dialog'

const props = defineProps<{ visible: boolean; busy: boolean; message: string }>()
const emit = defineEmits<{ confirm: []; close: [] }>()
const { t } = useI18n()

function close(): void {
  if (!props.busy) emit('close')
}
</script>

<template>
  <Dialog :visible="visible" modal :header="t('entry.clearInvoice.title')" class="entry-dialog" :draggable="false" @update:visible="close">
    <p class="dialog-invoiced">{{ message }}</p>
    <template #footer>
      <Button :label="t('entry.clearInvoice.keep')" severity="secondary" autofocus :disabled="busy" @click="close" />
      <Button :label="t('entry.clearInvoice.confirm')" severity="warn" :loading="busy" @click="emit('confirm')" />
    </template>
  </Dialog>
</template>
