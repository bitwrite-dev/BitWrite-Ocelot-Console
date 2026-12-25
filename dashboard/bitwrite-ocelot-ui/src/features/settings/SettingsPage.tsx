import { Globe2, ShieldCheck } from 'lucide-react'

import { useEnvironment } from '../../app/environment-context'
import { ENVIRONMENTS } from '../../app/environment-storage'
import type { EnvironmentName } from '../../app/environment-storage'

const labels: Record<EnvironmentName, string> = {
  development: 'Development',
  production: 'Production',
  staging: 'Staging',
  uat: 'Uat',
  test: 'Test',
}

export function SettingsPage() {
  const { environment, setEnvironment } = useEnvironment()

  return (
    <div className="page-content settings-page">
      <div className="page-heading">
        <div>
          <div className="eyebrow">SYSTEM / CONTROL PLANE</div>
          <h1>Settings</h1>
          <p>Choose the Environment that the Control Plane will work with.</p>
        </div>
      </div>

      <section className="settings-section" aria-labelledby="environment-settings-title">
        <div className="settings-section-heading">
          <div className="settings-section-icon"><Globe2 size={18} /></div>
          <div>
            <h2 id="environment-settings-title">Active Environment</h2>
            <p>This selection is saved in this browser and applied to Environment-scoped API requests.</p>
          </div>
        </div>
        <div className="settings-field">
          <label htmlFor="active-environment">Environment</label>
          <select
            id="active-environment"
            value={environment ?? ''}
            onChange={(event) => setEnvironment(event.target.value ? event.target.value as EnvironmentName : null)}
          >
            <option value="">Select an Environment</option>
            {ENVIRONMENTS.map((value) => <option key={value} value={value}>{labels[value]}</option>)}
          </select>
          <small>Changing the Environment clears cached data from the previous Environment. No Environment is selected automatically.</small>
        </div>
        <div className="settings-current" role="status">
          {environment ? <><span className="settings-current-dot" /><span>Requests will use</span><strong>{environment}</strong></> : <><ShieldCheck size={14} /><span>Select an Environment to enable Environment-scoped requests.</span></>}
        </div>
      </section>
    </div>
  )
}
