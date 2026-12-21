<!--
  Pagina «Impostazioni», in due riquadri.
  - Lingua e Paese: la lingua dell'interfaccia (e dei testi del servizio e dell'MCP) e il Paese di cui il calendario mostra
    le festività, oppure nessuno. Gli elenchi vengono dal servizio (GET /api/settings, letto da i18n.ts); una scelta si
    salva subito (PATCH /api/settings) e la pagina si ridisegna nella lingua nuova senza ricaricare. Un cambio fatto
    altrove (un'altra scheda, l'MCP) arriva con l'avviso dal vivo.
  - Orario di lavoro: inizio e fine della giornata, pausa facoltativa e giorni lavorativi. Il calendario lo usa per la
    vista «solo ore lavorative» e per scurire le ore non lavorative (fuori orario, pausa, giorni non lavorativi). Gli
    orari si scelgono a quarti d'ora, come quelli delle voci. Le regole stanno nel servizio, che rifiuta un orario
    incoerente con il motivo; dall'MCP si fa lo stesso. Quando l'orario cambia da un'altra strada la pagina lo rilegge,
    ma solo se il modulo non ha modifiche non salvate.
  I testi vengono dall'area «settings» dei file delle lingue; i nomi dei giorni da Intl, nella lingua scelta.
-->
<script setup lang="ts">
import { computed, onMounted, reactive, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import Button from 'openvue/button'
import ToggleSwitch from 'openvue/toggleswitch'
import { useToast } from 'openvue/usetoast'
import { api, type WorkSchedule } from '../api'
import { intlLocale, saveSettings, settings } from '../i18n'
import { useLiveReload } from '../live'
import { useBusyAction } from '../shared'
import MenuButton from './MenuButton.vue'

const toast = useToast()
const { t } = useI18n()
const { busy, perform, reportFailure } = useBusyAction()
const { busy: savingLanguage, perform: performLanguage } = useBusyAction()

const QUARTERS = Array.from({ length: 96 }, (_, index) =>
  `${String(Math.floor(index / 4)).padStart(2, '0')}:${String((index % 4) * 15).padStart(2, '0')}`)

// Giorni dell'orario, 1 lunedì … 7 domenica, con il nome breve nella lingua scelta: il 1° gennaio 2024 era un lunedì.
const days = computed(() => {
  const format = new Intl.DateTimeFormat(intlLocale(), { timeZone: 'UTC', weekday: 'short' })
  return [1, 2, 3, 4, 5, 6, 7].map((value) => ({ value, label: format.format(new Date(Date.UTC(2024, 0, value))) }))
})

// Valore del Paese «nessuno» nella tendina e nel PATCH: toglie le festività.
const NO_COUNTRY = 'none'

/**
 * Salva la lingua o il Paese scelti nella tendina; la pagina si ridisegna da sola con le impostazioni restituite. Se il
 * servizio rifiuta, la tendina torna al valore salvato e l'avviso dice il motivo.
 */
async function chooseSetting(select: HTMLSelectElement, body: { language?: string; country?: string }, saved: () => string): Promise<void> {
  const ok = await performLanguage(() => saveSettings(body))
  if (ok) toast.add({ severity: 'success', summary: t('settings.languageSaved'), life: 3000 })
  else select.value = saved()
}

function onLanguageChange(event: Event): void {
  const select = event.target as HTMLSelectElement
  void chooseSetting(select, { language: select.value }, () => settings.value?.language ?? '')
}

function onCountryChange(event: Event): void {
  const select = event.target as HTMLSelectElement
  void chooseSetting(select, { country: select.value }, () => settings.value?.country ?? NO_COUNTRY)
}

// Modulo e ultimo orario letto dal servizio: il confronto dice se ci sono modifiche non salvate.
const form = reactive({ start: '07:00', end: '19:00', hasBreak: false, breakStart: '13:00', breakEnd: '14:00', days: [1, 2, 3, 4, 5] as number[] })
const saved = ref<WorkSchedule | null>(null)

function fill(schedule: WorkSchedule): void {
  saved.value = schedule
  Object.assign(form, {
    start: schedule.start,
    end: schedule.end,
    hasBreak: schedule.breakStart !== null,
    breakStart: schedule.breakStart ?? form.breakStart,
    breakEnd: schedule.breakEnd ?? form.breakEnd,
    days: [...schedule.days],
  })
}

const dirty = computed(() => {
  const current = saved.value
  if (current === null) return false
  return form.start !== current.start || form.end !== current.end
    || form.hasBreak !== (current.breakStart !== null)
    || (form.hasBreak && (form.breakStart !== current.breakStart || form.breakEnd !== current.breakEnd))
    || [...form.days].sort().join() !== current.days.join()
})

async function load(): Promise<void> {
  if (dirty.value) return
  try {
    fill(await api.workSchedule())
  } catch (failure) {
    reportFailure(failure)
  }
}

function toggleDay(day: number): void {
  form.days = form.days.includes(day) ? form.days.filter((value) => value !== day) : [...form.days, day].sort()
}

async function save(): Promise<void> {
  let result: WorkSchedule | null = null
  const ok = await perform(async () => {
    result = await api.updateWorkSchedule(form.hasBreak
      ? { start: form.start, end: form.end, breakStart: form.breakStart, breakEnd: form.breakEnd, days: form.days }
      : { start: form.start, end: form.end, removeBreak: true, days: form.days })
  })
  if (!ok || result === null) return
  fill(result)
  toast.add({ severity: 'success', summary: t('settings.scheduleSaved'), detail: t('settings.scheduleSavedDetail'), life: 4000 })
}

onMounted(load)
useLiveReload(() => void load())
</script>

<template>
  <header class="toolbar">
    <MenuButton />
    <div class="toolbar-nav">
      <h1 class="toolbar-title">{{ t('settings.title') }}</h1>
    </div>
  </header>

  <main class="settings">
    <!-- Lo stacco fra i due riquadri sta qui perché styles.css non ha ancora una regola per più riquadri. -->
    <section class="settings-card dialog-form" data-language-settings>
      <h2 class="settings-title">{{ t('settings.languageTitle') }}</h2>
      <p class="field-hint">{{ t('settings.languageHint') }}</p>
      <div class="settings-row">
        <div class="field">
          <label for="settings-language">{{ t('settings.language') }}</label>
          <select
            id="settings-language"
            class="p-inputtext p-component p-inputtext-fluid native-select"
            :value="settings?.language"
            :disabled="savingLanguage || !settings"
            @change="onLanguageChange"
          >
            <option v-for="option in settings?.languages ?? []" :key="option.code" :value="option.code" :lang="option.code">{{ option.name }}</option>
          </select>
        </div>
        <div class="field">
          <label for="settings-country">{{ t('settings.country') }}</label>
          <select
            id="settings-country"
            class="p-inputtext p-component p-inputtext-fluid native-select"
            :value="settings?.country ?? NO_COUNTRY"
            :disabled="savingLanguage || !settings"
            @change="onCountryChange"
          >
            <option :value="NO_COUNTRY">{{ t('settings.noCountry') }}</option>
            <option v-for="option in settings?.countries ?? []" :key="option.code" :value="option.code">{{ option.name }}</option>
          </select>
        </div>
      </div>
    </section>

    <form class="settings-card dialog-form" @submit.prevent="save">
      <h2 class="settings-title">{{ t('settings.scheduleTitle') }}</h2>
      <p class="field-hint">{{ t('settings.scheduleHint') }}</p>
      <div class="settings-row">
        <div class="field">
          <label for="work-start">{{ t('settings.start') }}</label>
          <select id="work-start" v-model="form.start" class="p-inputtext p-component p-inputtext-fluid time-select">
            <option v-for="option in QUARTERS" :key="option" :value="option">{{ option }}</option>
          </select>
        </div>
        <div class="field">
          <label for="work-end">{{ t('settings.end') }}</label>
          <select id="work-end" v-model="form.end" class="p-inputtext p-component p-inputtext-fluid time-select">
            <option v-for="option in QUARTERS" :key="option" :value="option">{{ option }}</option>
          </select>
        </div>
      </div>

      <label class="field-switch"><ToggleSwitch v-model="form.hasBreak" input-id="work-has-break" /> {{ t('settings.break') }}</label>
      <div v-if="form.hasBreak" class="settings-row">
        <div class="field">
          <label for="break-start">{{ t('settings.breakFrom') }}</label>
          <select id="break-start" v-model="form.breakStart" class="p-inputtext p-component p-inputtext-fluid time-select">
            <option v-for="option in QUARTERS" :key="option" :value="option">{{ option }}</option>
          </select>
        </div>
        <div class="field">
          <label for="break-end">{{ t('settings.breakTo') }}</label>
          <select id="break-end" v-model="form.breakEnd" class="p-inputtext p-component p-inputtext-fluid time-select">
            <option v-for="option in QUARTERS" :key="option" :value="option">{{ option }}</option>
          </select>
        </div>
      </div>

      <fieldset class="settings-days">
        <legend class="field-label">{{ t('settings.workingDays') }}</legend>
        <label v-for="day in days" :key="day.value" class="settings-day">
          <input type="checkbox" :checked="form.days.includes(day.value)" :data-day="day.value" @change="toggleDay(day.value)" /> {{ day.label }}
        </label>
      </fieldset>

      <div class="settings-actions">
        <span v-if="dirty" class="muted" data-unsaved>{{ t('settings.unsaved') }}</span>
        <Button type="submit" :label="t('common.save')" :loading="busy" :disabled="!dirty || form.days.length === 0" />
      </div>
    </form>
  </main>
</template>
