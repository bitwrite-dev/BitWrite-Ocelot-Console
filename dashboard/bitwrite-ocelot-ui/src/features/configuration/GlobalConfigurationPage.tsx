import { useEffect, useMemo, useState } from 'react'
import type { ReactNode } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { AlertCircle, Check, Clock3, Gauge, Globe2, HelpCircle, Network, RotateCcw, Save, ShieldCheck, SlidersHorizontal } from 'lucide-react'
import { useEnvironment } from '../../app/environment-context'
import { OcelotJsonPreview } from '../../components/OcelotJsonPreview'
import { getGlobalConfiguration, updateGlobalConfiguration } from '../../api/global-configuration'
import type { GlobalConfiguration, UpdateGlobalConfigurationRequest } from '../../api/global-configuration'

interface ConfigurationDraft {
  baseUrl: string
  requestIdKey: string
  downstreamScheme: string
  timeout: string
  rateLimit: { disableRateLimitHeaders: boolean; quotaExceededMessage: string; httpStatusCode: string; clientIdHeader: string }
  qoS: { timeoutValue: string; durationOfBreak: string }
  httpHandler: { useProxy: boolean; expect100Continue: boolean; maxConnectionsPerServer: string }
  serviceDiscovery: { provider: string; host: string; port: string; type: string; configurationText: string }
}

const blankDraft: ConfigurationDraft = {
  baseUrl: '', requestIdKey: '', downstreamScheme: '', timeout: '',
  rateLimit: { disableRateLimitHeaders: false, quotaExceededMessage: '', httpStatusCode: '429', clientIdHeader: 'ClientId' },
  qoS: { timeoutValue: '', durationOfBreak: '' },
  httpHandler: { useProxy: true, expect100Continue: false, maxConnectionsPerServer: '' },
  serviceDiscovery: { provider: '', host: '', port: '', type: '', configurationText: '' },
}

function toText(value: number | null | undefined) { return value == null ? '' : String(value) }
function toNullableText(value: string) { const result = value.trim(); return result === '' ? null : result }
function toNullableNumber(value: string) { const result = value.trim(); if (!result) return null; const number = Number(result); return Number.isFinite(number) ? number : null }

function replaceUrlScheme(value: string, scheme: string): string {
  const trimmed = value.trim()
  if (!trimmed || !scheme) return value
  // Only update an existing absolute URL; never invent a host for an empty or invalid Base URL.
  if (!/^[a-z][a-z0-9+.-]*:\/\/[^\s/]+/i.test(trimmed)) return value
  return trimmed.replace(/^[a-z][a-z0-9+.-]*:/i, `${scheme.toLowerCase()}:`)
}

function configurationToDraft(config: GlobalConfiguration): ConfigurationDraft {
  return {
    baseUrl: config.baseUrl ?? '',
    requestIdKey: config.requestIdKey ?? '',
    downstreamScheme: config.downstreamScheme ?? '',
    timeout: toText(config.timeout),
    rateLimit: {
      disableRateLimitHeaders: config.rateLimit?.disableRateLimitHeaders ?? false,
      quotaExceededMessage: config.rateLimit?.quotaExceededMessage ?? '',
      httpStatusCode: toText(config.rateLimit?.httpStatusCode ?? 429),
      clientIdHeader: config.rateLimit?.clientIdHeader ?? 'ClientId',
    },
    qoS: {
      timeoutValue: toText(config.qoS?.timeoutValue),
      durationOfBreak: toText(config.qoS?.durationOfBreak),
    },
    httpHandler: {
      useProxy: config.httpHandler?.useProxy ?? true,
      expect100Continue: config.httpHandler?.expect100Continue ?? false,
      maxConnectionsPerServer: toText(config.httpHandler?.maxConnectionsPerServer),
    },
    serviceDiscovery: {
      provider: config.serviceDiscovery?.provider ?? '',
      host: config.serviceDiscovery?.host ?? '',
      port: toText(config.serviceDiscovery?.port),
      type: config.serviceDiscovery?.type ?? '',
      configurationText: Object.entries(config.serviceDiscovery?.configuration ?? {}).map(([key, value]) => `${key}: ${value}`).join('\n'),
    },
  }
}

function pairsFromText(value: string): Record<string, string> {
  const pairs: Record<string, string> = {}
  for (const line of value.split('\n')) {
    const current = line.trim()
    if (!current) continue
    const separator = current.indexOf(':')
    if (separator <= 0) continue
    pairs[current.slice(0, separator).trim()] = current.slice(separator + 1).trim()
  }
  return pairs
}

function toRequest(draft: ConfigurationDraft, baseline: ConfigurationDraft): UpdateGlobalConfigurationRequest {
  const qosChanged = JSON.stringify(draft.qoS) !== JSON.stringify(baseline.qoS)
  const rateLimitChanged = JSON.stringify(draft.rateLimit) !== JSON.stringify(baseline.rateLimit)
  return {
    // The current command handler treats null as "leave unchanged". Empty
    // strings are therefore used for the two nullable text fields that support
    // clearing; scheme/timeout retain their persisted value when left blank.
    baseUrl: draft.baseUrl.trim(),
    requestIdKey: draft.requestIdKey.trim(),
    downstreamScheme: toNullableText(draft.downstreamScheme) ?? (baseline.downstreamScheme.trim() || null),
    timeout: toNullableNumber(draft.timeout) ?? toNullableNumber(baseline.timeout),
    rateLimit: rateLimitChanged ? {
      disableRateLimitHeaders: draft.rateLimit.disableRateLimitHeaders,
      quotaExceededMessage: toNullableText(draft.rateLimit.quotaExceededMessage),
      httpStatusCode: toNullableNumber(draft.rateLimit.httpStatusCode),
      clientIdHeader: toNullableText(draft.rateLimit.clientIdHeader),
    } : null,
    // The existing backend has legacy QoS values (for example 90000/30000)
    // while its request DTO currently validates edited values in the 1..3600 range.
    // Leave QoS untouched unless the operator explicitly changes that section.
    qoS: qosChanged ? {
      timeoutValue: Number(draft.qoS.timeoutValue),
      durationOfBreak: Number(draft.qoS.durationOfBreak),
    } : null,
    httpHandler: {
      useProxy: draft.httpHandler.useProxy,
      expect100Continue: draft.httpHandler.expect100Continue,
      maxConnectionsPerServer: toNullableNumber(draft.httpHandler.maxConnectionsPerServer),
    },
    serviceDiscovery: {
      provider: toNullableText(draft.serviceDiscovery.provider),
      host: toNullableText(draft.serviceDiscovery.host),
      port: toNullableNumber(draft.serviceDiscovery.port),
      type: toNullableText(draft.serviceDiscovery.type),
      configuration: pairsFromText(draft.serviceDiscovery.configurationText),
    },
  }
}

function sameDraft(a: ConfigurationDraft, b: ConfigurationDraft) {
  return JSON.stringify(a) === JSON.stringify(b)
}

function validate(draft: ConfigurationDraft, baseline: ConfigurationDraft) {
  const errors: Record<string, string> = {}
  if (draft.baseUrl.trim().length > 200) errors.baseUrl = 'Maximum length is 200 characters.'
  if (draft.baseUrl.trim() && !/^(?:https?|grpcs?):\/\/[^\s/]+/i.test(draft.baseUrl.trim())) errors.baseUrl = 'Use a valid http://, https://, grpc:// or grpcs:// URL.'
  if (draft.requestIdKey.trim().length > 100) errors.requestIdKey = 'Maximum length is 100 characters.'
  if (draft.downstreamScheme.trim().length > 50) errors.downstreamScheme = 'Maximum length is 50 characters.'
  if (draft.downstreamScheme.trim() && !['http', 'https', 'grpc', 'grpcs'].includes(draft.downstreamScheme.trim().toLowerCase())) errors.downstreamScheme = 'Allowed values: http, https, grpc, grpcs.'
  if (draft.serviceDiscovery.provider.trim().length > 100) errors.provider = 'Maximum length is 100 characters.'
  if (draft.serviceDiscovery.host.trim().length > 200) errors.discovery = 'Maximum host length is 200 characters.'
  if (draft.serviceDiscovery.type.trim().length > 100) errors.type = 'Maximum length is 100 characters.'
  const timeout = draft.timeout.trim()
  if (timeout && (!Number.isInteger(Number(timeout)) || Number(timeout) < 1 || Number(timeout) > 300000)) errors.timeout = 'Enter a whole number between 1 and 300,000 ms.'
  const statusCode = draft.rateLimit.httpStatusCode.trim()
  if (statusCode && (!Number.isInteger(Number(statusCode)) || Number(statusCode) < 100 || Number(statusCode) > 599)) errors.httpStatusCode = 'Enter an HTTP status code between 100 and 599.'
  if (draft.rateLimit.quotaExceededMessage.length > 1000) errors.quotaExceededMessage = 'Maximum length is 1,000 characters.'
  if (draft.rateLimit.clientIdHeader.trim().length > 100) errors.clientIdHeader = 'Maximum length is 100 characters.'
  const qosChanged = JSON.stringify(draft.qoS) !== JSON.stringify(baseline.qoS)
  if (qosChanged) {
    for (const [key, label] of [['timeoutValue', 'Timeout value'], ['durationOfBreak', 'Duration of break']] as const) {
      const value = draft.qoS[key].trim()
      if (!Number.isInteger(Number(value)) || Number(value) < 1 || Number(value) > 3600) errors[key] = `${label}: backend accepts whole numbers from 1 to 3,600.`
    }
  }
  const connections = draft.httpHandler.maxConnectionsPerServer.trim()
  if (connections && (!Number.isInteger(Number(connections)) || Number(connections) < 1 || Number(connections) > 10000)) errors.maxConnectionsPerServer = 'Enter a whole number between 1 and 10,000.'
  const port = draft.serviceDiscovery.port.trim()
  if (port && (!Number.isInteger(Number(port)) || Number(port) < 1 || Number(port) > 65535)) errors.port = 'Enter a port between 1 and 65,535.'
  if (draft.serviceDiscovery.host.trim() && !draft.serviceDiscovery.provider.trim()) errors.discovery = 'A provider is required when a discovery host is configured.'
  for (const line of draft.serviceDiscovery.configurationText.split('\n')) {
    if (line.trim() && line.trim().indexOf(':') <= 0) { errors.configurationText = 'Use one key: value pair per line.'; break }
  }
  return errors
}

function timestamp(value: string) {
  const date = new Date(value)
  return Number.isNaN(date.getTime()) ? value : date.toLocaleString()
}

function Field({ id, label, value, onChange, hint, error, type = 'text', placeholder, help }: {
  id: string; label: string; value: string; onChange: (value: string) => void; hint?: string; error?: string; type?: string; placeholder?: string; help?: string
}) {
  return <div className="gc-field">
    <div className="gc-field-label-row"><label htmlFor={id}>{label}</label>{help && <span className="gc-help-wrap"><button className="gc-help-trigger" type="button" aria-label={`Help: ${label}`}><HelpCircle size={14} /></button><span className="gc-help-tooltip" role="tooltip">{help}</span></span>}</div>
    <input id={id} type={type} value={value} placeholder={placeholder} onChange={event => onChange(event.target.value)} aria-invalid={Boolean(error)} />
    {hint && <small>{hint}</small>}
    {error && <span className="gc-field-error">{error}</span>}
  </div>
}

function Toggle({ id, label, description, checked, onChange }: { id: string; label: string; description: string; checked: boolean; onChange: (value: boolean) => void }) {
  return <label className="gc-toggle" htmlFor={id}>
    <span><strong>{label}</strong><small>{description}</small></span>
    <input id={id} type="checkbox" checked={checked} onChange={event => onChange(event.target.checked)} />
    <i aria-hidden="true" />
  </label>
}

function Section({ icon: Icon, eyebrow, title, description, children }: {
  icon: typeof Globe2; eyebrow: string; title: string; description: string; children: ReactNode
}) {
  return <section className="gc-section">
    <header className="gc-section-heading"><div className="gc-section-icon"><Icon size={18} /></div><div><span>{eyebrow}</span><h2>{title}</h2><p>{description}</p></div></header>
    <div className="gc-section-body">{children}</div>
  </section>
}

export function GlobalConfigurationPage() {
  const { environment } = useEnvironment()
  const queryClient = useQueryClient()
  const queryKey = ['environment', environment, 'global-configuration'] as const
  const configQuery = useQuery({
    queryKey,
    queryFn: ({ signal }) => getGlobalConfiguration(signal),
    enabled: Boolean(environment),
  })
  const saveMutation = useMutation({
    mutationFn: updateGlobalConfiguration,
    onSuccess: async response => {
      queryClient.setQueryData(queryKey, response)
      await Promise.all([
        queryClient.invalidateQueries({ queryKey: ['environment', environment, 'draft-status'] }),
        queryClient.invalidateQueries({ queryKey }),
      ])
    },
  })
  const [baseline, setBaseline] = useState<ConfigurationDraft | null>(null)
  const [draft, setDraft] = useState<ConfigurationDraft>(blankDraft)
  const [savedAt, setSavedAt] = useState<string | null>(null)

  useEffect(() => {
    if (!configQuery.data) return
    const next = configurationToDraft(configQuery.data)
    setBaseline(next)
    setDraft(next)
  }, [configQuery.data])

  const errors = useMemo(() => baseline ? validate(draft, baseline) : {}, [draft, baseline])
  const dirty = Boolean(baseline && !sameDraft(draft, baseline))
  const hasErrors = Object.keys(errors).length > 0

  if (!environment) return <div className="page-content gc-page"><div className="page-heading"><div><div className="eyebrow">GATEWAY MANAGEMENT / ENVIRONMENT</div><h1>Global Configuration</h1><p>Select an Environment in Settings to manage its Ocelot configuration.</p></div></div><div className="gc-empty"><Globe2 size={22} /><strong>No active Environment</strong><span>Choose an Environment from Settings before loading global configuration.</span></div></div>
  if (configQuery.isPending) return <div className="page-content gc-page"><div className="page-heading"><div><div className="eyebrow">GATEWAY MANAGEMENT / ENVIRONMENT</div><h1>Global Configuration</h1><p>Environment-wide Ocelot configuration shared by all Gateway Nodes.</p></div></div><div className="gc-loading">Loading global configuration…</div></div>
  if (configQuery.isError || !configQuery.data || !baseline) return <div className="page-content gc-page"><div className="page-heading"><div><div className="eyebrow">GATEWAY MANAGEMENT / ENVIRONMENT</div><h1>Global Configuration</h1><p>Environment-wide Ocelot configuration shared by all Gateway Nodes.</p></div></div><div className="gc-error" role="alert"><AlertCircle size={19} /><div><strong>Could not load global configuration</strong><p>{configQuery.error instanceof Error ? configQuery.error.message : 'The API did not return a configuration document.'}</p></div><button className="gc-button gc-button--secondary" onClick={() => void configQuery.refetch()}>Retry</button></div></div>

  const config = configQuery.data
  const update = <T extends keyof ConfigurationDraft>(key: T, value: ConfigurationDraft[T]) => setDraft(current => ({ ...current, [key]: value }))
  const updateNested = <T extends 'rateLimit' | 'qoS' | 'httpHandler' | 'serviceDiscovery'>(key: T, value: ConfigurationDraft[T]) => setDraft(current => ({ ...current, [key]: value }))

  return <div className="page-content gc-page">
    <div className="page-heading">
      <div><div className="eyebrow">GATEWAY MANAGEMENT / ENVIRONMENT</div><h1>Global Configuration</h1><p>One Environment-wide Ocelot configuration document shared by every Gateway Node.</p></div>
      <div className="gc-heading-status"><span className={config.isDraft ? 'gc-state gc-state--draft' : 'gc-state gc-state--clean'}>{config.isDraft ? 'Draft changes' : 'Captured by Snapshot'}</span><small>Updated {timestamp(config.updatedAt)}</small></div>
    </div>

    <div className="gc-notice"><ShieldCheck size={18} /><div><strong>Shared Environment configuration</strong><p>These settings apply to all Gateway Nodes in this Environment. Saving records desired configuration; it does not change the configuration currently executed by Gateway Nodes. A new Snapshot and Publication are required to deliver the change.</p></div></div>

    <div className="gc-editor-layout">
      <form className="gc-editor-form" onSubmit={event => { event.preventDefault(); if (!hasErrors && dirty && baseline) saveMutation.mutate(toRequest(draft, baseline), { onSuccess: response => { const next = configurationToDraft(response); setBaseline(next); setDraft(next); setSavedAt(response.updatedAt) } }) }}>
      <Section icon={Globe2} eyebrow="01 / CORE" title="Core request settings" description="Base address, request identification and default downstream transport.">
        <div className="gc-grid">
          <Field id="gc-base-url" label="Base URL" value={draft.baseUrl} onChange={value => update('baseUrl', value)} error={errors.baseUrl} hint="Base address associated with the Gateway configuration." help="The public base address of this Gateway. Ocelot uses it when generating URLs for features that need an absolute Gateway address. Enter the scheme and host, for example https://gateway.example.com; this is not a downstream service address." placeholder="https://api.example.com" />
          <div className="gc-field gc-scheme-field">
            <div className="gc-field-label-row"><label id="gc-scheme-label">Downstream scheme</label><span className="gc-help-wrap"><button className="gc-help-trigger" type="button" aria-label="Help: Downstream scheme"><HelpCircle size={14} /></button><span className="gc-help-tooltip" role="tooltip">Default protocol used when forwarding requests to downstream services whose route configuration does not specify a scheme. Choose HTTP or HTTPS for HTTP services, or gRPC or gRPCS for gRPC services.</span></span></div>
            <div className="gc-scheme-picker" role="group" aria-labelledby="gc-scheme-label">
              {['http', 'https', 'grpc', 'grpcs'].map(scheme => <button key={scheme} type="button" className={`gc-scheme-option ${draft.downstreamScheme.toLowerCase() === scheme ? 'is-selected' : ''}`} aria-pressed={draft.downstreamScheme.toLowerCase() === scheme} onClick={() => setDraft(current => ({ ...current, downstreamScheme: scheme, baseUrl: replaceUrlScheme(current.baseUrl, scheme) }))}>
                <span className="gc-scheme-indicator" />{scheme.toUpperCase()}
              </button>)}
            </div>
            <small>Default protocol for downstream services. Accepted values: http, https, grpc and grpcs.</small>
            {errors.downstreamScheme && <span className="gc-field-error">{errors.downstreamScheme}</span>}
          </div>
          <Field id="gc-request-id" label="Request ID header" value={draft.requestIdKey} onChange={value => update('requestIdKey', value)} hint="Header used to read and propagate request identifiers." help="The HTTP header name Ocelot uses for the request identifier. This helps correlate a request across the Gateway and downstream services. A common value is X-Request-Id." placeholder="X-Request-Id" />
          <Field id="gc-timeout" label="Global timeout (milliseconds)" type="number" value={draft.timeout} onChange={value => update('timeout', value)} error={errors.timeout} hint="Optional. Blank preserves the current value; the current API does not expose a clear operation for an existing timeout." help="The default request timeout in milliseconds. For example, 90000 means 90 seconds. It is a default for routes that do not define their own timeout. Leaving this blank keeps the existing value; it does not clear it." placeholder="90000" />
        </div>
      </Section>

      <Section icon={Gauge} eyebrow="02 / TRAFFIC POLICY" title="Rate limiting" description="Configure Ocelot's global rate-limit response and client-identification options. The actual limit, period and enablement are configured on each Route.">
        <div className="gc-grid">
          <Toggle id="gc-rate-disable-headers" label="Disable rate-limit headers" description="Suppress the X-Rate-Limit and Retry-After response headers." checked={draft.rateLimit.disableRateLimitHeaders} onChange={value => updateNested('rateLimit', { ...draft.rateLimit, disableRateLimitHeaders: value })} />
          <Field id="gc-rate-status" label="HTTP status code" type="number" value={draft.rateLimit.httpStatusCode} onChange={value => updateNested('rateLimit', { ...draft.rateLimit, httpStatusCode: value })} error={errors.httpStatusCode} hint="Status returned when a request exceeds its configured limit. Default: 429." help="The HTTP status code returned when a route's rate limit is exceeded. Ocelot uses 429 (Too Many Requests) by default." placeholder="429" />
          <Field id="gc-rate-client-header" label="Client ID header" value={draft.rateLimit.clientIdHeader} onChange={value => updateNested('rateLimit', { ...draft.rateLimit, clientIdHeader: value })} error={errors.clientIdHeader} hint="Header used to identify the requesting client. Default: ClientId." help="The incoming HTTP header Ocelot reads to identify a client for rate limiting. It defaults to ClientId. Make sure clients send this header and that its value is validated by your authentication/security layer." placeholder="ClientId" />
          <Field id="gc-rate-message" label="Quota exceeded message" value={draft.rateLimit.quotaExceededMessage} onChange={value => updateNested('rateLimit', { ...draft.rateLimit, quotaExceededMessage: value })} error={errors.quotaExceededMessage} hint="Optional response message shown after a client exceeds its limit." help="Custom response text returned when a request exceeds its configured rate limit. Leave blank to use Ocelot's default message." placeholder="Rate limit exceeded. Please try again later." />
        </div>
      </Section>

      <Section icon={Clock3} eyebrow="03 / RESILIENCE" title="Quality of Service" description="Timeout and circuit-break duration used by the QoS policy.">
        <div className="gc-grid">
          <Field id="gc-qos-timeout" label="Timeout value" type="number" value={draft.qoS.timeoutValue} onChange={value => updateNested('qoS', { ...draft.qoS, timeoutValue: value })} error={errors.timeoutValue} hint="When edited, the current API validator accepts 1–3,600." />
          <Field id="gc-qos-break" label="Duration of break" type="number" value={draft.qoS.durationOfBreak} onChange={value => updateNested('qoS', { ...draft.qoS, durationOfBreak: value })} error={errors.durationOfBreak} hint="When edited, the current API validator accepts 1–3,600." />
        </div>
      </Section>

      <Section icon={SlidersHorizontal} eyebrow="04 / HTTP TRANSPORT" title="HTTP handler" description="Configure the downstream HTTP client used by the Gateway.">
        <div className="gc-grid">
          <Toggle id="gc-use-proxy" label="Use proxy" description="Allow the HTTP handler to use the configured proxy." checked={draft.httpHandler.useProxy} onChange={value => updateNested('httpHandler', { ...draft.httpHandler, useProxy: value })} />
          <Toggle id="gc-expect-continue" label="Expect 100-continue" description="Enable the HTTP 100-continue handshake." checked={draft.httpHandler.expect100Continue} onChange={value => updateNested('httpHandler', { ...draft.httpHandler, expect100Continue: value })} />
          <Field id="gc-max-connections" label="Max connections per server" type="number" value={draft.httpHandler.maxConnectionsPerServer} onChange={value => updateNested('httpHandler', { ...draft.httpHandler, maxConnectionsPerServer: value })} error={errors.maxConnectionsPerServer} hint="Optional. Allowed range: 1–10,000." placeholder="Default" />
        </div>
      </Section>

      <Section icon={Network} eyebrow="05 / DISCOVERY" title="Service discovery" description="Optional provider settings. Leave the provider empty when discovery is not used.">
        <div className="gc-grid">
          <Field id="gc-provider" label="Provider" value={draft.serviceDiscovery.provider} onChange={value => updateNested('serviceDiscovery', { ...draft.serviceDiscovery, provider: value })} error={errors.provider} hint="For example Consul or Eureka." />
          <Field id="gc-discovery-type" label="Discovery type" value={draft.serviceDiscovery.type} onChange={value => updateNested('serviceDiscovery', { ...draft.serviceDiscovery, type: value })} error={errors.type} />
          <Field id="gc-discovery-host" label="Host" value={draft.serviceDiscovery.host} onChange={value => updateNested('serviceDiscovery', { ...draft.serviceDiscovery, host: value })} error={errors.discovery} />
          <Field id="gc-discovery-port" label="Port" type="number" value={draft.serviceDiscovery.port} onChange={value => updateNested('serviceDiscovery', { ...draft.serviceDiscovery, port: value })} error={errors.port} hint="Optional. Range: 1–65,535." />
        </div>
        <div className="gc-textarea-field"><label htmlFor="gc-discovery-configuration">Provider configuration</label><textarea id="gc-discovery-configuration" rows={5} value={draft.serviceDiscovery.configurationText} onChange={event => updateNested('serviceDiscovery', { ...draft.serviceDiscovery, configurationText: event.target.value })} placeholder={'PollingInterval: 5000\nNamespace: Production'} aria-invalid={Boolean(errors.configurationText)} /><small>Enter one key: value pair per line. The first colon separates the key and value.</small>{errors.configurationText && <span className="gc-field-error">{errors.configurationText}</span>}</div>
      </Section>

      {saveMutation.error && <div className="gc-error gc-error--inline" role="alert"><AlertCircle size={17} /><div><strong>Configuration was not saved</strong><p>{saveMutation.error instanceof Error ? saveMutation.error.message : 'The API rejected the update.'}</p></div></div>}
      {savedAt && <div className="gc-success" role="status"><Check size={16} />Saved successfully at {timestamp(savedAt)}. The Environment now has updated desired configuration pending Snapshot capture.</div>}
      <div className="gc-savebar"><div><strong>{dirty ? 'Unsaved form changes' : config.isDraft ? 'Saved changes are waiting for a Snapshot' : 'Configuration is up to date'}</strong><small>{dirty ? 'Save your edits to persist them as desired configuration.' : config.isDraft ? 'This document is marked Draft by the backend.' : `Last updated ${timestamp(config.updatedAt)}`}</small></div><div><button type="button" className="gc-button gc-button--secondary" disabled={!dirty || saveMutation.isPending} onClick={() => { setDraft(baseline); saveMutation.reset(); setSavedAt(null) }}><RotateCcw size={14} />Reset</button><button type="submit" className="gc-button gc-button--primary" disabled={!dirty || hasErrors || saveMutation.isPending}><Save size={14} />{saveMutation.isPending ? 'Saving…' : 'Save configuration'}</button></div></div>
      </form>
      <aside className="gc-preview-column" aria-label="Ocelot configuration preview">
      <OcelotJsonPreview
          className="gc-ocelot-preview"
          value={{
            GlobalConfiguration: {
              BaseUrl: draft.baseUrl.trim() || 'http://localhost:5000',
              RequestIdKey: draft.requestIdKey.trim() || 'X-Request-Id',
              DownstreamScheme: draft.downstreamScheme.trim().toLowerCase() || 'http',
              ...((config.rateLimit || (baseline && JSON.stringify(draft.rateLimit) !== JSON.stringify(baseline.rateLimit))) ? {
                RateLimitOptions: {
                  DisableRateLimitHeaders: draft.rateLimit.disableRateLimitHeaders,
                  QuotaExceededMessage: draft.rateLimit.quotaExceededMessage || null,
                  HttpStatusCode: Number(draft.rateLimit.httpStatusCode || 429),
                  ClientIdHeader: draft.rateLimit.clientIdHeader || 'ClientId',
                },
              } : {}),
            },
          }}
          note={<p>This preview reflects the <code>GlobalConfiguration</code> object emitted by the backend ConfigurationBuilder. QoS, HTTP handler and service-discovery fields are management settings that the current Ocelot ConfigurationBuilder does not emit into this object.</p>}
        />
      </aside>
    </div>
  </div>
}
