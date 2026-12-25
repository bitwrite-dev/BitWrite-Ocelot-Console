import { useEffect, useMemo, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { AlertCircle, Check, Globe2, Lock, Save, Settings2 } from 'lucide-react'

import { useEnvironment } from '../../app/environment-context'
import { ENVIRONMENTS } from '../../app/environment-storage'
import type { EnvironmentName } from '../../app/environment-storage'
import { completeFirstRun, getSystemSettings, updateSystemSettings } from '../../api/settings'
import type { SystemSettings } from '../../api/settings'

interface OperationalDraft {
  pollIntervalSeconds: string
  auditLogRetentionDays: string
  snapshotRetentionCount: string
}

const labels: Record<EnvironmentName, string> = {
  development: 'Development',
  production: 'Production',
  staging: 'Staging',
  uat: 'Uat',
  test: 'Test',
}

const settingsQueryKey = ['system-settings'] as const

function draftFromSettings(settings: SystemSettings): OperationalDraft {
  return {
    pollIntervalSeconds: String(settings.pollIntervalSeconds),
    auditLogRetentionDays: String(settings.auditLogRetentionDays),
    snapshotRetentionCount: String(settings.snapshotRetentionCount),
  }
}

function validateDraft(draft: OperationalDraft): Partial<Record<keyof OperationalDraft, string>> {
  const errors: Partial<Record<keyof OperationalDraft, string>> = {}
  const poll = Number(draft.pollIntervalSeconds)
  const audit = Number(draft.auditLogRetentionDays)
  const snapshots = Number(draft.snapshotRetentionCount)

  if (!Number.isInteger(poll) || poll < 5 || poll > 3600) {
    errors.pollIntervalSeconds = 'Enter a whole number between 5 and 3600.'
  }
  if (!Number.isInteger(audit) || audit < 0 || audit > 3650) {
    errors.auditLogRetentionDays = 'Enter 0 (keep forever) or a number up to 3650.'
  }
  if (!Number.isInteger(snapshots) || snapshots < 0) {
    errors.snapshotRetentionCount = 'Enter 0 (keep all) or a positive number.'
  }
  return errors
}

function formatTimestamp(value: string | null): string {
  if (!value) return '—'
  const parsed = new Date(value)
  return Number.isNaN(parsed.getTime()) ? value : parsed.toLocaleString()
}

export function SettingsPage() {
  const queryClient = useQueryClient()
  const { environment, setEnvironment } = useEnvironment()
  const [environmentDraft, setEnvironmentDraft] = useState<EnvironmentName | ''>(environment ?? '')
  const [draft, setDraft] = useState<OperationalDraft>({
    pollIntervalSeconds: '',
    auditLogRetentionDays: '',
    snapshotRetentionCount: '',
  })
  const [version, setVersion] = useState('')
  const [operator, setOperator] = useState('')
  const [saveMessage, setSaveMessage] = useState<string | null>(null)

  const settingsQuery = useQuery({
    queryKey: settingsQueryKey,
    queryFn: ({ signal }) => getSystemSettings(signal),
  })
  const settings = settingsQuery.data

  useEffect(() => {
    setEnvironmentDraft(environment ?? '')
  }, [environment])

  useEffect(() => {
    if (settings) setDraft(draftFromSettings(settings))
  }, [settings])

  const errors = useMemo(() => validateDraft(draft), [draft])
  const isInitialised = settings?.isInitialised ?? false
  const operationalDirty = Boolean(settings) && JSON.stringify(draft) !== JSON.stringify(draftFromSettings(settings!))
  const environmentDirty = environmentDraft !== (environment ?? '')
  const firstRunReady = Boolean(version) && Object.keys(errors).length === 0

  const updateMutation = useMutation({
    mutationFn: updateSystemSettings,
    onSuccess: async () => {
      await queryClient.invalidateQueries({ queryKey: settingsQueryKey })
    },
  })
  const firstRunMutation = useMutation({
    mutationFn: completeFirstRun,
    onSuccess: async () => {
      await queryClient.invalidateQueries({ queryKey: settingsQueryKey })
    },
  })

  async function save() {
    setSaveMessage(null)
    try {
      if (!settings) return

      if (!settings.isInitialised && version) {
        if (!firstRunReady) return
        await firstRunMutation.mutateAsync({
          ocelotVersion: version,
          initiatedBy: operator.trim() || undefined,
          pollIntervalSeconds: Number(draft.pollIntervalSeconds),
          auditLogRetentionDays: Number(draft.auditLogRetentionDays),
          snapshotRetentionCount: Number(draft.snapshotRetentionCount),
        })
      } else if (settings.isInitialised && operationalDirty) {
        await updateMutation.mutateAsync({
          pollIntervalSeconds: Number(draft.pollIntervalSeconds),
          auditLogRetentionDays: Number(draft.auditLogRetentionDays),
          snapshotRetentionCount: Number(draft.snapshotRetentionCount),
        })
      }

      if (environmentDirty) setEnvironment(environmentDraft || null)
      setSaveMessage('Settings saved successfully.')
    } catch {
      // The mutation error is rendered below; do not persist a new Environment
      // when the server-side settings update failed.
    }
  }

  const isSaving = updateMutation.isPending || firstRunMutation.isPending
  const hasChanges = isInitialised
    ? operationalDirty || environmentDirty
    : environmentDirty || (Boolean(version) && firstRunReady)
  const saveError = updateMutation.error ?? firstRunMutation.error

  const environmentSection = (
    <section className="settings-section" aria-labelledby="environment-settings-title">
      <div className="settings-section-heading">
        <div className="settings-section-icon"><Globe2 size={18} /></div>
        <div><h2 id="environment-settings-title">Active Environment</h2><p>Select which Environment scopes the Control Plane's Environment-specific API requests.</p></div>
      </div>
      <div className="settings-field">
        <label htmlFor="active-environment">Environment</label>
        <select id="active-environment" value={environmentDraft} onChange={(event) => setEnvironmentDraft(event.target.value as EnvironmentName | '')}>
          <option value="">Select an Environment</option>
          {ENVIRONMENTS.map((value) => <option key={value} value={value}>{labels[value]}</option>)}
        </select>
        <small>The selection is applied only after Save and is remembered in this browser.</small>
      </div>
      <div className="settings-current" role="status">
        {environment ? <><span className="settings-current-dot" /><span>Currently active</span><strong>{labels[environment]}</strong></> : <><AlertCircle size={14} /><span>No Environment is currently active.</span></>}
      </div>
    </section>
  )

  if (settingsQuery.isPending) {
    return (
      <div className="page-content settings-page">
        <div className="page-heading"><div><div className="eyebrow">SYSTEM / CONTROL PLANE</div><h1>Settings</h1><p>System-wide configuration and Environment context.</p></div></div>
        {environmentSection}
        <div className="settings-loading">Loading system settings…</div>
        <div className="settings-savebar"><span>{environmentDirty ? 'You have an unsaved Environment selection.' : 'Environment selection is saved.'}</span><button type="button" className="settings-button settings-button--primary" onClick={() => setEnvironment(environmentDraft || null)} disabled={!environmentDirty}><Save size={15} />Save Environment</button></div>
      </div>
    )
  }

  if (settingsQuery.isError || !settings) {
    const message = settingsQuery.error instanceof Error ? settingsQuery.error.message : 'The settings endpoint did not return data.'
    return (
      <div className="page-content settings-page">
        <div className="page-heading"><div><div className="eyebrow">SYSTEM / CONTROL PLANE</div><h1>Settings</h1><p>System-wide configuration and Environment context.</p></div></div>
        {environmentSection}
        <section className="settings-section settings-error" role="alert">
          <AlertCircle size={20} />
          <div><strong>Could not load system settings</strong><p>{message}</p><small>The backend protects GET /api/v1/settings with the settings.read permission. The current new-dashboard API client does not yet provide an authenticated session, so Ocelot version and operational values cannot be read or saved until authentication is connected.</small></div>
          <button type="button" className="settings-button settings-button--secondary" onClick={() => void settingsQuery.refetch()}>Try again</button>
        </section>
        <div className="settings-savebar"><span>{environmentDirty ? 'You have an unsaved Environment selection.' : 'Environment selection is saved.'}</span><button type="button" className="settings-button settings-button--primary" onClick={() => setEnvironment(environmentDraft || null)} disabled={!environmentDirty}><Save size={15} />Save Environment</button></div>
      </div>
    )
  }

  return (
    <div className="page-content settings-page">
      <div className="page-heading">
        <div>
          <div className="eyebrow">SYSTEM / CONTROL PLANE</div>
          <h1>Settings</h1>
          <p>System-wide configuration for this Control Plane installation.</p>
        </div>
      </div>

      {environmentSection}

      <section className="settings-section" aria-labelledby="ocelot-version-title">
        <div className="settings-section-heading">
          <div className="settings-section-icon"><Lock size={18} /></div>
          <div><h2 id="ocelot-version-title">Ocelot version</h2><p>The target version used when generating Ocelot configuration artifacts.</p></div>
        </div>
        {settings.isInitialised ? (
          <div className="settings-readonly">
            <div className="settings-version-value"><span>Ocelot</span><strong>{settings.ocelotVersion}</strong></div>
            <dl><dt>Selected at</dt><dd>{formatTimestamp(settings.ocelotVersionSelectedAt)}</dd><dt>Selected by</dt><dd>{settings.ocelotVersionSelectedBy ?? '—'}</dd></dl>
            <small>This version is chosen once during first-run setup and cannot be changed afterwards.</small>
          </div>
        ) : (
          <div className="settings-field settings-field--wide">
            <label htmlFor="ocelot-version">Choose the Ocelot version for this installation</label>
            <select id="ocelot-version" value={version} onChange={(event) => setVersion(event.target.value)}>
              <option value="">Select an available version</option>
              {settings.availableOcelotVersions.map((candidate) => <option key={candidate} value={candidate}>{candidate}</option>)}
            </select>
            <label htmlFor="setup-operator">Setup operator (optional)</label>
            <input id="setup-operator" value={operator} maxLength={200} onChange={(event) => setOperator(event.target.value)} placeholder="Name recorded in the setup audit (optional)" />
            <small>This is a one-time decision and cannot be undone. The available list comes from the backend.</small>
          </div>
        )}
      </section>

      <section className="settings-section" aria-labelledby="operational-settings-title">
        <div className="settings-section-heading">
          <div className="settings-section-icon"><Settings2 size={18} /></div>
          <div><h2 id="operational-settings-title">Operational settings</h2><p>Control Plane polling and retention settings. These can be changed later.</p></div>
        </div>
        <div className="settings-operational-grid">
          <div className="settings-field">
            <label htmlFor="poll-interval">Poll interval (seconds)</label>
            <input id="poll-interval" type="number" min={5} max={3600} step={1} value={draft.pollIntervalSeconds} onChange={(event) => setDraft(current => ({ ...current, pollIntervalSeconds: event.target.value }))} />
            <small>How often a Gateway is asked for its configuration. Allowed range: 5–3600 seconds.</small>
            {errors.pollIntervalSeconds && <span className="settings-validation">{errors.pollIntervalSeconds}</span>}
          </div>
          <div className="settings-field">
            <label htmlFor="audit-retention">Audit retention (days)</label>
            <input id="audit-retention" type="number" min={0} max={3650} step={1} value={draft.auditLogRetentionDays} onChange={(event) => setDraft(current => ({ ...current, auditLogRetentionDays: event.target.value }))} />
            <small>Set to 0 to keep audit entries forever.</small>
            {errors.auditLogRetentionDays && <span className="settings-validation">{errors.auditLogRetentionDays}</span>}
          </div>
          <div className="settings-field">
            <label htmlFor="snapshot-retention">Snapshots to keep</label>
            <input id="snapshot-retention" type="number" min={0} step={1} value={draft.snapshotRetentionCount} onChange={(event) => setDraft(current => ({ ...current, snapshotRetentionCount: event.target.value }))} />
            <small>Set to 0 to keep all snapshots.</small>
            {errors.snapshotRetentionCount && <span className="settings-validation">{errors.snapshotRetentionCount}</span>}
          </div>
        </div>
      </section>

      {saveError && <div className="settings-form-error" role="alert"><AlertCircle size={15} />{saveError instanceof Error ? saveError.message : 'Could not save settings.'}</div>}
      {saveMessage && <div className="settings-form-success" role="status"><Check size={15} />{saveMessage}</div>}
      <div className="settings-savebar">
        <span>{hasChanges ? 'You have unsaved changes.' : 'All changes are saved.'}</span>
        <button type="button" className="settings-button settings-button--primary" onClick={() => void save()} disabled={!hasChanges || isSaving || (Boolean(version) && Object.keys(errors).length > 0) || (!settings.isInitialised && Boolean(version) && !firstRunReady)}>
          <Save size={15} />{isSaving ? 'Saving…' : 'Save'}
        </button>
      </div>
    </div>
  )
}
