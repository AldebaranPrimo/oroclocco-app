<!--
  Pagina «Clienti»: elenco, aggiunta, modifica e archiviazione dei clienti, con le stesse regole dell'MCP. Qui si indica
  la denominazione completa che compare accanto alla sigla nelle tendine, nell'esportazione e nel file, e la tariffa
  oraria che ereditano i progetti del cliente senza una tariffa propria. «Cliente personale» segna il cliente dei progetti
  personali: in elenco ha la casetta accanto alla sigla, i suoi progetti la portano ovunque e le loro voci nuove nascono
  non fatturabili. Il colore del cliente è la banda delle sue voci nel calendario e la base delle sfumature dei suoi
  progetti: se non lo si sceglie, o con «Usa il colore automatico», il servizio ne assegna uno, segnato «automatico».
  L'elenco si rilegge da solo quando i dati cambiano da un'altra strada; una finestra aperta resta com'è.
  Testi nei file delle lingue, area «clients»; la tariffa si mostra e si legge nel formato della lingua scelta.
-->
<script setup lang="ts">
import { computed, onMounted, reactive, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import Button from 'openvue/button'
import Dialog from 'openvue/dialog'
import InputText from 'openvue/inputtext'
import ToggleSwitch from 'openvue/toggleswitch'
import { api, type Client, type ClientBody } from '../api'
import { intlLocale } from '../i18n'
import { useLiveReload } from '../live'
import { colorOrNeutral, formatRate, parseDecimal, sameColor, useFailureToast } from '../shared'
import MenuButton from './MenuButton.vue'
import PersonalIcon from './PersonalIcon.vue'

const reportFailure = useFailureToast()
const { t } = useI18n()

/** Tariffa in centesimi come la si scrive nel campo, nel formato della lingua scelta e senza separatore delle migliaia: «62,5». */
const editableRate = (cents: number) => new Intl.NumberFormat(intlLocale(), { useGrouping: false, maximumFractionDigits: 2 }).format(cents / 100)

const clients = ref<Client[]>([])
const showArchived = ref(false)
const editing = ref<Client | 'new' | null>(null)
// color: il colore scelto, '' per quello automatico.
const form = reactive({ name: '', fullName: '', rate: '', email: '', address: '', note: '', personal: false, color: '' })

const visibleClients = computed(() => clients.value.filter((client) => showArchived.value || !client.archived))

/**
 * Colore mostrato dal campo quando vale quello automatico: il colore automatico del cliente, se lo sta già usando;
 * altrimenti non si conosce ancora (lo assegna il servizio al salvataggio) e il campo resta grigio.
 */
const automaticPreview = computed(() => {
  const current = editing.value
  return colorOrNeutral(current !== null && current !== 'new' && current.color === '' ? current.effectiveColor : '')
})

// Le riletture possono sovrapporsi (dopo un salvataggio e all'avviso del servizio): vale solo l'ultima risposta.
let loadRequest = 0
async function load(): Promise<void> {
  const current = ++loadRequest
  try {
    const loaded = await api.clients(true)
    if (current === loadRequest) clients.value = loaded
  } catch (failure) {
    if (current === loadRequest) reportFailure(failure)
  }
}

onMounted(load)
useLiveReload(load)

function open(client: Client | 'new'): void {
  editing.value = client
  Object.assign(form, client === 'new'
    ? { name: '', fullName: '', rate: '', email: '', address: '', note: '', personal: false, color: '' }
    : {
        name: client.name,
        fullName: client.fullName,
        rate: client.hourlyRateCents === null ? '' : editableRate(client.hourlyRateCents),
        email: client.email,
        address: client.address,
        note: client.note,
        personal: client.personal,
        color: client.color,
      })
}

/** Il colore preso dal campo diventa il colore scelto, anche se il campo mostrava quello automatico. */
const pickColor = (event: Event) => { form.color = (event.target as HTMLInputElement).value }

/** Esegue la scrittura, chiude la finestra e ricarica l'elenco; in caso di errore lo mostra e lascia la finestra aperta. */
async function perform(action: () => Promise<unknown>): Promise<void> {
  try {
    await action()
    editing.value = null
    await load()
  } catch (failure) {
    reportFailure(failure)
  }
}

/**
 * La tariffa si scrive in euro, nel formato della lingua scelta, e si salva in centesimi; vuota la toglie. Un numero non
 * valido o ambiguo (parseDecimal dà NaN) o negativo non si salva e lo dice un avviso. Il colore si manda solo se è
 * cambiato: '' fa tornare il cliente al colore automatico.
 */
function save(): Promise<void> {
  const current = editing.value
  const rate = parseDecimal(form.rate, true)
  if (rate !== null && (Number.isNaN(rate) || rate < 0)) {
    reportFailure(new Error(Number.isNaN(rate) ? t('common.invalidNumber') : t('clients.invalidRate')))
    return Promise.resolve()
  }
  const body: ClientBody = {
    name: form.name,
    fullName: form.fullName,
    email: form.email,
    address: form.address,
    note: form.note,
    hourlyRateCents: rate,
    removeHourlyRate: rate === null,
    personal: form.personal,
  }
  if (!sameColor(form.color, current === 'new' || current === null ? '' : current.color)) body.color = form.color
  return perform(() => (current === 'new' || current === null ? api.addClient(body) : api.updateClient(current.id, body)))
}

const toggleArchived = (client: Client) => perform(() => api.archiveClient(client.id, !client.archived))
</script>

<template>
  <header class="toolbar">
    <MenuButton />
    <div class="toolbar-nav">
      <h1 class="toolbar-title">{{ t('menu.pages.clients') }}</h1>
    </div>
    <div class="toolbar-tools">
      <label class="toolbar-switch"><ToggleSwitch v-model="showArchived" input-id="show-archived" /> {{ t('clients.showArchived') }}</label>
      <Button :label="t('clients.newClient')" size="small" @click="open('new')" />
    </div>
  </header>

  <main class="catalog">
    <div class="catalog-scroll">
      <table class="catalog-table">
        <thead><tr><th>{{ t('clients.name') }}</th><th>{{ t('clients.fullName') }}</th><th>{{ t('clients.color') }}</th><th class="number">{{ t('clients.rateColumn') }}</th><th>{{ t('clients.email') }}</th><th>{{ t('clients.note') }}</th><th /></tr></thead>
        <tbody>
          <tr v-for="client in visibleClients" :key="client.id" :class="{ archived: client.archived }" :data-client="client.name">
            <td><button type="button" class="link" @click="open(client)">{{ client.name }}</button><PersonalIcon v-if="client.personal" :label="t('clients.personal')" /></td>
            <td><span v-if="client.fullName">{{ client.fullName }}</span><span v-else class="missing">{{ t('clients.missing') }}</span></td>
            <td>
              <span class="swatch" :style="{ background: colorOrNeutral(client.effectiveColor) }" :data-client-color="colorOrNeutral(client.effectiveColor)" />
              <span v-if="client.color === ''" class="muted">{{ t('clients.automatic') }}</span>
            </td>
            <td class="number" data-rate>{{ formatRate(client.hourlyRateCents) }}</td>
            <td>{{ client.email }}</td>
            <td>{{ client.note }}</td>
            <td class="actions"><Button :label="client.archived ? t('clients.restore') : t('clients.archive')" text size="small" severity="secondary" @click="toggleArchived(client)" /></td>
          </tr>
        </tbody>
      </table>
    </div>
  </main>

  <Dialog :visible="editing !== null" modal :header="editing === 'new' ? t('clients.newClient') : t('clients.client')" class="entry-dialog" :draggable="false" @update:visible="editing = null">
    <form id="client-form" class="dialog-form" @submit.prevent="save">
      <div class="field"><label for="client-name">{{ t('clients.name') }}</label><InputText id="client-name" v-model="form.name" fluid required /></div>
      <div class="field"><label for="client-full-name">{{ t('clients.fullName') }}</label><InputText id="client-full-name" v-model="form.fullName" fluid /></div>
      <div class="field">
        <label for="client-color">{{ t('clients.color') }}</label>
        <div class="color-field">
          <input
            id="client-color"
            class="color-input"
            type="color"
            :value="form.color || automaticPreview"
            @input="pickColor"
          />
          <span v-if="form.color === ''" class="muted">{{ t('clients.automatic') }}</span>
          <button v-else type="button" class="link" @click="form.color = ''">{{ t('clients.useAutomatic') }}</button>
        </div>
        <p class="field-hint">{{ t('clients.colorHint') }}</p>
      </div>
      <div class="field"><label for="client-rate">{{ t('clients.rate') }}</label><InputText id="client-rate" v-model="form.rate" inputmode="decimal" fluid /></div>
      <div class="field"><label for="client-email">{{ t('clients.email') }}</label><InputText id="client-email" v-model="form.email" type="email" fluid /></div>
      <div class="field"><label for="client-address">{{ t('clients.address') }}</label><InputText id="client-address" v-model="form.address" fluid /></div>
      <div class="field"><label for="client-note">{{ t('clients.note') }}</label><InputText id="client-note" v-model="form.note" fluid /></div>
      <div>
        <label class="field-switch"><ToggleSwitch v-model="form.personal" input-id="client-personal" /> {{ t('clients.personal') }}</label>
        <p class="field-hint">{{ t('clients.personalHint') }}</p>
      </div>
    </form>
    <template #footer>
      <Button :label="t('common.cancel')" text severity="secondary" @click="editing = null" />
      <Button type="submit" form="client-form" :label="editing === 'new' ? t('clients.add') : t('common.save')" />
    </template>
  </Dialog>
</template>
