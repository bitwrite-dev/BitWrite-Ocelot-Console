import { useState } from 'react'
import { ArrowRight, LockKeyhole, ShieldCheck } from 'lucide-react'
import { useAuth } from '../../app/auth-context'

export function LoginPage() {
  const { login } = useAuth()
  const [username, setUsername] = useState('')
  const [password, setPassword] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [submitting, setSubmitting] = useState(false)

  async function handleSubmit(event: React.FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (submitting) return
    setError(null)
    setSubmitting(true)
    try {
      await login(username.trim(), password)
    } catch (reason) {
      setError(reason instanceof Error ? reason.message : 'Sign in failed. Please try again.')
    } finally {
      setSubmitting(false)
    }
  }

  return <main className="login-screen">
    <section className="login-brand-panel">
      <div className="login-brand-top">
        <div className="brand-mark"><span /><span /><span /></div>
        <div><strong>bitwrite</strong><span>OCELOT CONSOLE</span></div>
      </div>
      <div className="login-brand-copy">
        <span className="login-brand-kicker"><ShieldCheck size={14} /> CONTROL PLANE ACCESS</span>
        <h1>Operate your Gateway fleet with confidence.</h1>
        <p>Manage your Ocelot environment, publish validated configuration and observe the runtime state of every Gateway Node from one secure workspace.</p>
      </div>
      <div className="login-brand-foot">BITWRITE OCELOT CONSOLE · SECURE WORKSPACE</div>
    </section>
    <section className="login-form-panel">
      <div className="login-card">
        <div className="login-card-kicker">WELCOME BACK</div>
        <h2>Sign in to your console</h2>
        <p className="login-card-description">Enter your Control Plane account credentials to continue.</p>
        <form onSubmit={handleSubmit}>
          <div className="login-field">
            <label htmlFor="login-username">Username</label>
            <input id="login-username" name="username" type="text" autoComplete="username" placeholder="Enter your username" value={username} onChange={event => setUsername(event.target.value)} disabled={submitting} required autoFocus />
          </div>
          <div className="login-field">
            <label htmlFor="login-password">Password</label>
            <input id="login-password" name="password" type="password" autoComplete="current-password" placeholder="Enter your password" value={password} onChange={event => setPassword(event.target.value)} disabled={submitting} required />
          </div>
          {error && <div className="login-error" role="alert">{error}</div>}
          <button className="login-submit" type="submit" disabled={submitting || !username.trim() || !password}>
            {submitting ? 'Signing in…' : 'Sign in'} {!submitting && <ArrowRight size={15} />}
          </button>
        </form>
        <p className="login-help"><LockKeyhole size={13} style={{ display: 'inline', verticalAlign: 'middle', marginRight: 5 }} /> Access is managed by your Control Plane administrator.</p>
      </div>
    </section>
  </main>
}
