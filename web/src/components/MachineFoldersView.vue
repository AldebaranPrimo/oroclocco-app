<!--
  Pagina «Cartelle di lavoro»: abbinamento delle cartelle in cui si aprono le sessioni di Claude Code ai progetti, perché le
  ore macchina (pagina «Ore macchina») vadano ai progetti giusti. In alto le cartelle con sessioni registrate e nessun
  abbinamento, con sessioni, ore e periodo; sotto le cartelle abbinate, una riga per cartella con i suoi progetti come
  etichette. Una cartella può servire più progetti alla pari (un progetto e il suo forfait): le sue ore macchina vanno al
  gruppo. Un abbinamento vale anche per le cartelle che la cartella contiene e per le sessioni già registrate; se più
  abbinamenti la coprono vince il più specifico: le regole stanno nel servizio, come per l'MCP (link_folder,
  unlink_folder_project, list_unlinked_folders).
  La finestra serve per abbinare una cartella da abbinare (la si può accorciare a una cartella che la contiene), per
  aggiungere un abbinamento nuovo e per aggiungere un progetto a una cartella già abbinata. Un progetto si toglie dalla sua
  etichetta, con una seconda pressione di conferma; tolto l'ultimo, le sessioni della cartella tornano da abbinare, nessuna
  ora si perde.
  Le cartelle temporanee (appoggio delle sessioni, aree di prova di Claude Desktop: le riconosce il servizio) non sono da
  abbinare: stanno in una sezione a parte, chiusa, senza pulsante; il servizio rifiuta comunque di abbinarle. Una temporanea
  usata in più giorni ha il segno «in più giorni» e apre la sezione: sta diventando un progetto, va spostata in una
  cartella vera; se l'utente ha chiesto di non vederla più (dall'MCP) ha invece il segno «ignorata» e non apre la sezione. Sotto
  ogni temporanea, i titoli delle sue sessioni, per riconoscere il lavoro fatto lì.
  La pagina si rilegge da sola quando i dati cambiano da un'altra strada; la finestra aperta resta com'è.
  Testi nei file delle lingue, area «folders».
-->
<script setup lang="ts">
import { computed, onMounted, reactive, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import Button from 'openvue/button'
import Dialog from 'openvue/dialog'
import InputText from 'openvue/inputtext'
import Select from 'openvue/select'
import { api, type MachineFolderLink, type MachineFolderProject, type Project, type UnmatchedFolder } from '../api'
import { useLiveReload } from '../live'
import { compareText, fullLabel, useBusyAction, type Choice } from '../shared'
import { formatDate, formatDuration } from '../time'
import MenuButton from './MenuButton.vue'
import PersonalIcon from './PersonalIcon.vue'

const { busy, perform, reportFailure } = useBusyAction()
const { t } = useI18n()

const unmatched = ref<UnmatchedFolder[]>([])
const toLink = computed(() => unmatched.value.filter((folder) => !folder.temporary))
const temporary = computed(() => unmatched.value.filter((folder) => folder.temporary))
const temporarySeconds = computed(() => temporary.value.reduce((sum, folder) => sum + folder.seconds, 0))
const hasAnomaly = computed(() => temporary.value.some((folder) => folder.anomaly))
const links = ref<MachineFolderLink[]>([])
const projects = ref<Project[]>([])

/** Finestra aperta: un abbinamento nuovo (link null) o un progetto da aggiungere a una cartella già abbinata. */
const editing = ref<{ link: MachineFolderLink | null } | null>(null)
const form = reactive({ folder: '', projectId: null as number | null })

/** Etichetta in attesa della seconda pressione che toglie il progetto dalla cartella. */
const confirming = ref<{ linkId: number; projectId: number } | null>(null)

/** Progetti attivi da scegliere, senza quelli già abbinati alla cartella della finestra. */
const projectOptions = computed<Choice[]>(() => {
  const linked = new Set(editing.value?.link?.projects.map((project) => project.projectId) ?? [])
  return projects.value
    .filter((project) => !project.archived && !linked.has(project.id))
    .map((project) => ({ id: project.id, label: fullLabel(project.name, project.fullName), personal: project.clientPersonal }))
    .sort((a, b) => compareText(a.label, b.label))
})

const projectLabel = (project: MachineFolderProject) => [project.projectName, project.clientName].filter(Boolean).join(' · ')
const periodLabel = (folder: UnmatchedFolder) => (folder.firstDate === folder.lastDate
  ? formatDate(folder.firstDate)
  : t('common.period.range', { from: formatDate(folder.firstDate), to: formatDate(folder.lastDate) }))
const isConfirming = (link: MachineFolderLink, project: MachineFolderProject) =>
  confirming.value?.linkId === link.id && confirming.value.projectId === project.projectId

// Le riletture possono sovrapporsi (dopo un salvataggio e all'avviso del servizio): vale solo l'ultima risposta.
let loadRequest = 0
async function load(): Promise<void> {
  const current = ++loadRequest
  try {
    const loaded = await Promise.all([api.unmatchedMachineFolders(), api.machineFolders(), api.projects(true)])
    if (current !== loadRequest) return
    ;[unmatched.value, links.value, projects.value] = loaded
  } catch (failure) {
    if (current === loadRequest) reportFailure(failure)
  }
}

onMounted(load)
useLiveReload(load)

function open(link: MachineFolderLink | null, folder = ''): void {
  editing.value = { link }
  form.folder = link?.folder ?? folder
  form.projectId = null
  confirming.value = null
}

const close = () => { editing.value = null }

async function save(): Promise<void> {
  const projectId = form.projectId
  if (projectId === null) return
  if (!(await perform(() => api.linkMachineFolder(form.folder.trim(), projectId)))) return
  close()
  await load()
}

/** Prima pressione: chiede conferma sull'etichetta; seconda: toglie il progetto dalla cartella. */
async function unlink(link: MachineFolderLink, project: MachineFolderProject): Promise<void> {
  if (!isConfirming(link, project)) {
    confirming.value = { linkId: link.id, projectId: project.projectId }
    return
  }
  if (!(await perform(() => api.unlinkMachineFolderProject(link.id, project.projectId)))) return
  confirming.value = null
  await load()
}
</script>

<template>
  <header class="toolbar">
    <MenuButton />
    <div class="toolbar-nav">
      <h1 class="toolbar-title">{{ t('menu.pages.folders') }}</h1>
    </div>
    <div class="toolbar-tools">
      <Button :label="t('folders.newLink')" size="small" @click="open(null)" />
    </div>
  </header>

  <main class="billing">
    <p class="billing-note muted">{{ t('folders.note') }}</p>

    <section class="billing-result" aria-labelledby="folders-unmatched-title">
      <h2 id="folders-unmatched-title" class="billing-heading">{{ t('folders.unmatchedTitle') }}</h2>
      <table class="catalog-table billing-table stack-table">
        <thead>
          <tr>
            <th>{{ t('folders.folder') }}</th><th class="number">{{ t('folders.sessions') }}</th><th class="number">{{ t('folders.hours') }}</th>
            <th>{{ t('folders.period') }}</th><th />
          </tr>
        </thead>
        <tbody>
          <tr v-for="folder in toLink" :key="folder.folder" :data-unmatched-folder="folder.folder">
            <td class="billing-name"><span class="machine-folder">{{ folder.folder }}</span></td>
            <td class="number" :data-label="t('folders.sessions')">{{ folder.sessions }}</td>
            <td class="number" :data-label="t('folders.hours')">{{ formatDuration(folder.seconds) }}</td>
            <td :data-label="t('folders.period')">{{ periodLabel(folder) }}</td>
            <td class="actions"><Button :label="t('folders.linkButton')" text size="small" @click="open(null, folder.folder)" /></td>
          </tr>
          <tr v-if="toLink.length === 0"><td colspan="5" class="billing-empty">{{ t('folders.noUnmatched') }}</td></tr>
        </tbody>
      </table>
    </section>

    <details v-if="temporary.length > 0" class="billing-result machine-temporary" :open="hasAnomaly" data-temporary-section>
      <summary class="billing-heading">
        {{ t('folders.temporaryTitle') }} <span class="muted">· {{ temporary.length }}, {{ formatDuration(temporarySeconds) }}</span>
        <span v-if="hasAnomaly" class="machine-flag">{{ t('folders.anomaly') }}</span>
      </summary>
      <p class="billing-note muted machine-temporary-note">{{ t('folders.temporaryNote') }}</p>
      <table class="catalog-table billing-table stack-table">
        <thead>
          <tr>
            <th>{{ t('folders.folder') }}</th><th class="number">{{ t('folders.sessions') }}</th><th class="number">{{ t('folders.hours') }}</th>
            <th>{{ t('folders.period') }}</th>
          </tr>
        </thead>
        <tbody>
          <tr v-for="folder in temporary" :key="folder.folder" :data-temporary-folder="folder.folder" :data-anomaly="folder.anomaly || undefined">
            <td class="billing-name">
              <span class="machine-folder">{{ folder.folder }}</span>
              <span v-if="folder.anomaly" class="machine-flag">{{ t('folders.moreDays') }}</span>
              <span v-else-if="folder.dismissed" class="muted machine-dismissed" data-dismissed>{{ t('folders.dismissed') }}</span>
              <span v-for="title in folder.titles" :key="title" class="field-hint machine-project-hint" data-title>{{ t('folders.sessionTitle', { title }) }}</span>
            </td>
            <td class="number" :data-label="t('folders.sessions')">{{ folder.sessions }}</td>
            <td class="number" :data-label="t('folders.hours')">{{ formatDuration(folder.seconds) }}</td>
            <td :data-label="t('folders.period')">{{ periodLabel(folder) }}</td>
          </tr>
        </tbody>
      </table>
    </details>

    <section class="billing-result" aria-labelledby="folders-links-title">
      <h2 id="folders-links-title" class="billing-heading">{{ t('folders.linksTitle') }}</h2>
      <table class="catalog-table billing-table stack-table">
        <thead>
          <tr><th>{{ t('folders.folder') }}</th><th>{{ t('folders.projects') }}</th><th /></tr>
        </thead>
        <tbody>
          <tr v-for="link in links" :key="link.id" :data-link="link.folder">
            <td class="billing-name"><span class="machine-folder">{{ link.folder }}</span></td>
            <td :data-label="t('folders.projects')">
              <span class="machine-projects">
                <span
                  v-for="project in link.projects"
                  :key="project.projectId"
                  class="machine-project"
                  :class="{ confirming: isConfirming(link, project) }"
                  :data-project="project.projectName"
                >
                  {{ projectLabel(project) }}<PersonalIcon v-if="project.clientPersonal" />
                  <button
                    type="button"
                    class="machine-project-remove"
                    :aria-label="t(isConfirming(link, project) ? 'folders.confirmRemove' : 'folders.remove', { project: project.projectName })"
                    :disabled="busy"
                    @click="unlink(link, project)"
                  >{{ isConfirming(link, project) ? t('folders.removeAsk') : '×' }}</button>
                </span>
              </span>
              <span v-if="confirming?.linkId === link.id" class="field-hint machine-project-hint">
                {{ link.projects.length === 1 ? t('folders.removeLastHint') : t('folders.removeHint') }}
              </span>
            </td>
            <td class="actions"><Button :label="t('folders.addProject')" text size="small" severity="secondary" @click="open(link)" /></td>
          </tr>
          <tr v-if="links.length === 0"><td colspan="3" class="billing-empty">{{ t('folders.noLinks') }}</td></tr>
        </tbody>
      </table>
    </section>
  </main>

  <Dialog
    :visible="editing !== null"
    modal
    :header="editing?.link ? t('folders.dialogAdd') : t('folders.dialogLink')"
    class="entry-dialog"
    :draggable="false"
    @update:visible="close"
  >
    <form id="folder-form" class="dialog-form" @submit.prevent="save">
      <div class="field">
        <label for="folder-path">{{ t('folders.folder') }}</label>
        <InputText id="folder-path" v-model="form.folder" fluid required :readonly="editing?.link !== null" />
        <p v-if="!editing?.link" class="field-hint">{{ t('folders.shortenHint') }}</p>
        <p v-else class="field-hint">
          {{ t('folders.alreadyLinked', { projects: editing.link.projects.map((project) => project.projectName).join(' + ') }) }}
        </p>
      </div>
      <div class="field">
        <label for="folder-project">{{ t('folders.project') }}</label>
        <Select v-model="form.projectId" input-id="folder-project" :options="projectOptions" option-label="label" option-value="id" filter fluid :placeholder="t('folders.chooseProject')">
          <template #option="{ option }"><span>{{ option.label }}</span><PersonalIcon v-if="option.personal" /></template>
        </Select>
      </div>
    </form>
    <template #footer>
      <span class="dialog-spacer" />
      <Button :label="t('common.cancel')" text severity="secondary" @click="close" />
      <Button type="submit" form="folder-form" :label="editing?.link ? t('folders.add') : t('folders.link')" :disabled="form.projectId === null || !form.folder.trim()" :loading="busy" />
    </template>
  </Dialog>
</template>
