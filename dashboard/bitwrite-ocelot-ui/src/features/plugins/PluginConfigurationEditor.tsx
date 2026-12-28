import { useEffect, useMemo, useState } from 'react'
import { useMutation, useQuery } from '@tanstack/react-query'
import { AlertCircle, Braces, ChevronDown, Code2, FileJson, Plus, Save, ShieldCheck, Trash2 } from 'lucide-react'

import { OcelotJsonEditor } from '../../components/OcelotJsonPreview'
import { useEnvironment } from '../../app/environment-context'
import {
  getPluginConfigurationSchema, getPluginDefaultConfiguration, saveGatewayPluginConfiguration,
  type PluginCatalogEntry,
} from '../../api/plugins'


type JsonSchema = {
  type?: string
  title?: string
  description?: string
  properties?: Record<string, JsonSchema>
  required?: string[]
  additionalProperties?: boolean | JsonSchema
  propertyNames?: { pattern?: string; minLength?: number; maxLength?: number }
  maxProperties?: number
  enum?: (string | number | boolean)[]
  minimum?: number
  maximum?: number
  minLength?: number
  maxLength?: number
  pattern?: string
  default?: unknown
}

type ConditionalSchemaRule = {
  if?: { properties?: Record<string, { const?: unknown }> }
  then?: { required?: string[] }
}

function parseObject(value: string | null | undefined): Record<string, unknown> {
  if (!value) return {}
  try {
    const parsed: unknown = JSON.parse(value)
    return parsed && typeof parsed === 'object' && !Array.isArray(parsed)
      ? parsed as Record<string, unknown>
      : {}
  } catch {
    return {}
  }
}

export function isGatewayPluginGroup(value: string | number | null | undefined): boolean {
  const normalized = String(value ?? '').toLowerCase().replace(/[\s_-]/g, '')
  return normalized === '1' || normalized === 'gateway'
}

export function supportsSchemaDrivenForm(schema: JsonSchema): boolean {
  if (schema.type !== 'object' || !schema.properties || schema.additionalProperties === true) return false
  const rules = (schema as JsonSchema & { allOf?: ConditionalSchemaRule[] }).allOf ?? []
  const supportedRules = rules.every(rule => {
    const conditions = rule.if?.properties
    return Boolean(conditions && Object.keys(conditions).length === 1 &&
      typeof conditions.source?.const === 'string' &&
      Array.isArray(rule.then?.required) &&
      rule.then.required.length > 0 &&
      rule.then.required.every(key => Object.prototype.hasOwnProperty.call(schema.properties, key)))
  })
  return supportedRules && Object.values(schema.properties).every(property => {
    const scalar = ['string', 'number', 'integer', 'boolean'].includes(property.type ?? '') &&
      !property.properties && !property.enum?.some(value => typeof value === 'object')
    const stringMap = property.type === 'object' &&
      typeof property.additionalProperties === 'object' &&
      property.additionalProperties.type === 'string' &&
      !property.properties
    return scalar || stringMap
  })
}

export function PluginConfigurationEditor({ entry, configuration, revision, onSaved, embedded = false, scope = 'Gateway', onConfigurationChange, onSaveConfiguration }: {
  entry: PluginCatalogEntry
  configuration: string | null
  revision: number
  onSaved: () => void
  embedded?: boolean
  scope?: 'Gateway' | 'Service' | 'Route'
  onConfigurationChange?: (configuration: string) => void
  onSaveConfiguration?: (configuration: unknown) => Promise<unknown>
}) {
  const pluginId = entry.pluginId || entry.manifest?.id || ''
  const { environment } = useEnvironment()
  const [expanded, setExpanded] = useState(embedded)
  const [editorMode, setEditorMode] = useState<'visual' | 'json'>('visual')
  const defaultConfigurationQuery = useQuery({
    queryKey: ['plugin-default-configuration', environment, pluginId],
    queryFn: ({ signal }) => getPluginDefaultConfiguration(pluginId, signal),
    enabled: scope !== 'Gateway' && Boolean(pluginId) && expanded,
    retry: false,
  })
  const schemaQuery = useQuery({
    queryKey: ['plugin-configuration-schema', environment, pluginId, scope],
    queryFn: ({ signal }) => getPluginConfigurationSchema(pluginId, scope, signal),
    enabled: Boolean(pluginId) && expanded,
    retry: false,
  })
  const [json, setJson] = useState(configuration || '{}')
  const [message, setMessage] = useState<string | null>(null)
  const [fieldErrors, setFieldErrors] = useState<Record<string, string>>({})

  useEffect(() => setJson(
    configuration ||
    defaultConfigurationQuery.data?.configuration ||
    schemaQuery.data?.defaultConfiguration ||
    '{}',
  ), [configuration, defaultConfigurationQuery.data?.configuration, schemaQuery.data?.defaultConfiguration])

  const schemaResult = schemaQuery.data
  const parsedSchema = useMemo(() => {
    if (!schemaResult?.isValid) return null
    try { return JSON.parse(schemaResult.jsonSchema) as JsonSchema } catch { return null }
  }, [schemaResult])
  const useForm = Boolean(parsedSchema && supportsSchemaDrivenForm(parsedSchema))
  const value = useMemo(() => parseObject(json), [json])
  const save = useMutation({
    mutationFn: () => onSaveConfiguration
      ? onSaveConfiguration(JSON.parse(json))
      : saveGatewayPluginConfiguration(pluginId, JSON.parse(json), revision),
    onSuccess: () => {
      setMessage(onSaveConfiguration
        ? 'Plugin default configuration saved.'
        : 'Configuration saved as desired state. A new Snapshot and Publication are required before Gateway Nodes apply it.')
      onSaved()
    },
  })

  function updateField(key: string, next: unknown) {
    setJson(JSON.stringify({ ...value, [key]: next }, null, 2))
    setFieldErrors(current => ({ ...current, [key]: '' }))
    setMessage(null)
  }

  function validateFields() {
    const errors: Record<string, string> = {}
    if (!parsedSchema) return errors
    const conditionalRules = (parsedSchema as JsonSchema & { allOf?: ConditionalSchemaRule[] }).allOf ?? []
    const activeRequired = new Set([
      ...(parsedSchema.required || []),
      ...conditionalRules
        .filter(rule => {
          const expected = rule.if?.properties?.source?.const
          return expected !== undefined && value.source === expected
        })
        .flatMap(rule => rule.then?.required ?? []),
    ])
    for (const key of activeRequired) {
      if (value[key] === undefined || value[key] === null || value[key] === '') errors[key] = 'This field is required.'
    }
    for (const [key, property] of Object.entries(parsedSchema.properties || {})) {
      const current = value[key]
      if (current === undefined || current === null) continue
      if (property.type === 'string' && typeof current !== 'string') errors[key] = 'Enter text.'
      if (property.type === 'number' || property.type === 'integer') {
        if (typeof current !== 'number' || !Number.isFinite(current)) errors[key] = 'Enter a valid number.'
        else if (property.type === 'integer' && !Number.isInteger(current)) errors[key] = 'Enter a whole number.'
        else if (property.minimum !== undefined && current < property.minimum) errors[key] = `Minimum: ${property.minimum}.`
        else if (property.maximum !== undefined && current > property.maximum) errors[key] = `Maximum: ${property.maximum}.`
      }
      if (property.type === 'boolean' && typeof current !== 'boolean') errors[key] = 'Choose true or false.'
      if (property.type === 'string' && typeof current === 'string') {
        if (property.minLength !== undefined && current.length < property.minLength) errors[key] = `Minimum length: ${property.minLength}.`
        else if (property.maxLength !== undefined && current.length > property.maxLength) errors[key] = `Maximum length: ${property.maxLength}.`
        else if (property.pattern) {
          try { if (!new RegExp(property.pattern).test(current)) errors[key] = 'Value does not match the required format.' } catch { errors[key] = 'This field requires JSON editor mode.' }
        }
      }
      if (property.enum && !property.enum.includes(current as string | number | boolean)) errors[key] = 'Choose one of the declared values.'
      if (property.type === 'object' && current && typeof current === 'object' && !Array.isArray(current)) {
        const entries = Object.entries(current as Record<string, unknown>)
        if (property.maxProperties !== undefined && entries.length > property.maxProperties) errors[key] = `Maximum entries: ${property.maxProperties}.`
        const valueSchema = typeof property.additionalProperties === 'object' ? property.additionalProperties : undefined
        for (const [name, entryValue] of entries) {
          if (property.propertyNames?.minLength !== undefined && name.length < property.propertyNames.minLength) errors[key] = 'Header name is too short.'
          if (property.propertyNames?.maxLength !== undefined && name.length > property.propertyNames.maxLength) errors[key] = 'Header name is too long.'
          if (property.propertyNames?.pattern) {
            try { if (!new RegExp(property.propertyNames.pattern).test(name)) errors[key] = `Invalid entry name: ${name}.` } catch { errors[key] = 'Entry names require JSON editor mode.' }
          }
          if (typeof entryValue !== 'string') errors[key] = `Value for ${name} must be text.`
          else if (valueSchema?.maxLength !== undefined && entryValue.length > valueSchema.maxLength) errors[key] = `Value for ${name} exceeds ${valueSchema.maxLength} characters.`
        }
      }
    }
    return errors
  }

  function changeEditorMode(next: 'visual' | 'json') {
    if (next === 'visual' && editorMode === 'json') {
      try {
        const parsed: unknown = JSON.parse(json)
        if (!parsed || typeof parsed !== 'object' || Array.isArray(parsed)) {
          setMessage('Plugin configuration must be a JSON object before switching to Visual editor.')
          return
        }
      } catch {
        setMessage('Fix JSON syntax before switching to Visual editor.')
        return
      }
    }
    setEditorMode(next)
    setMessage(null)
  }

  function submit() {
    setMessage(null)
    let parsed: unknown
    try { parsed = JSON.parse(json) } catch { setMessage('Enter valid JSON before applying.'); return }
    if (!parsed || typeof parsed !== 'object' || Array.isArray(parsed)) { setMessage('Plugin configuration must be a JSON object.'); return }
    const errors = validateFields()
    setFieldErrors(errors)
    if (Object.values(errors).some(Boolean)) return
    if (onConfigurationChange) {
      onConfigurationChange(json)
      setMessage(`Configuration applied to this ${scope} draft. Save the resource to persist it.`)
    } else {
      save.mutate()
    }
  }

  const scopeLabel = scope === 'Gateway' ? 'Gateway · Environment-wide' : scope === 'Service' ? 'Service · Resource-level' : 'Route · Resource-level'
  const source = schemaResult?.defaultConfiguration
    ? `Schema defaults are available. Explicit ${scope} configuration takes precedence over defaults.`
    : 'No schema default is declared.'
  const hasExplicitConfiguration = Object.keys(parseObject(configuration)).length > 0

  return (
    <article className={'settings-section plugin-config-editor' + (expanded ? ' is-expanded' : '')}>
      {!embedded && <button
        type="button"
        className="plugin-config-card-trigger"
        aria-expanded={expanded}
        aria-controls={'plugin-config-body-' + pluginId}
        onClick={() => setExpanded(current => !current)}
      >
        <span className="plugin-config-card-icon"><Braces size={17} /></span>
        <span className="plugin-config-card-identity">
          <strong>{entry.manifest?.name || pluginId}</strong>
          <code>{pluginId}</code>
        </span>
        <span className="plugin-config-card-meta">
          <span>{scopeLabel}</span>
          <span className={'plugin-config-state' + (hasExplicitConfiguration ? ' is-configured' : '')}>
            {hasExplicitConfiguration ? 'Override configured' : 'No custom override'}
          </span>
        </span>
        <ChevronDown className="plugin-config-card-chevron" size={17} />
      </button>}

      {(expanded || embedded) && (
        <div className="plugin-config-editor-body" id={'plugin-config-body-' + pluginId}>
          {schemaQuery.isPending && <p className="plugin-config-loading">Loading configuration schema…</p>}
          {schemaQuery.isError && (
            <div className="settings-error" role="alert">
              <AlertCircle size={18} />
              <div>
                <strong>Schema unavailable</strong>
                <p>{schemaQuery.error instanceof Error ? schemaQuery.error.message : `This Plugin does not expose a ${scope} configuration schema through the Control Plane.`} You can still inspect the stored configuration in JSON mode only when a schema is available.</p>
              </div>
            </div>
          )}
          {schemaResult && !schemaResult.isValid && (
            <div className="settings-error" role="alert">
              <AlertCircle size={18} />
              <div>
                <strong>Plugin schema is invalid</strong>
                {schemaResult.diagnostics.map((item, index) => <p key={item.code + index}>{item.path || 'schema'}: {item.message}</p>)}
              </div>
            </div>
          )}
          {schemaResult?.isValid && (
            <>
              <div className="settings-current">
                <ShieldCheck size={15} />
                <span>{schemaResult.configurationRequirement} configuration</span>
                <strong>Schema v{schemaResult.schemaVersion || '—'}</strong>
              </div>
              <p className="plugin-config-source">{source}</p>

              {useForm && (
                <div className="plugin-config-modebar" role="group" aria-label="Configuration editing mode">
                  <span className="plugin-config-mode-label">EDITING MODE</span>
                  <div className="plugin-config-mode-switch">
                    <button
                      type="button"
                      className={editorMode === 'visual' ? 'is-active' : ''}
                      aria-pressed={editorMode === 'visual'}
                      onClick={() => changeEditorMode('visual')}
                    >
                      <Braces size={14} /> Visual editor
                    </button>
                    <button
                      type="button"
                      className={editorMode === 'json' ? 'is-active' : ''}
                      aria-pressed={editorMode === 'json'}
                      onClick={() => changeEditorMode('json')}
                    >
                      <Code2 size={14} /> JSON editor
                    </button>
                  </div>
                </div>
              )}

              {!useForm && (
                <div className="plugin-config-json-note">
                  <FileJson size={15} />
                  <span>This schema contains fields that cannot be represented safely by the Visual editor. Use the complete JSON editor to preserve the full configuration.</span>
                </div>
              )}

              {useForm && editorMode === 'visual' ? (
                <div className="plugin-config-fields">
                  {Object.entries(parsedSchema!.properties || {}).filter(([key]) => {
                    const rules = (parsedSchema as JsonSchema & { allOf?: ConditionalSchemaRule[] }).allOf ?? []
                    const condition = rules.find(rule => rule.then?.required?.includes(key))
                    if (!condition) return true
                    const expected = condition.if?.properties?.source?.const
                    return expected === undefined || value.source === expected
                  }).map(([key, property]) => {
                    const current = value[key] ?? property.default ?? ''
                    const rules = (parsedSchema as JsonSchema & { allOf?: ConditionalSchemaRule[] }).allOf ?? []
                    const required = (parsedSchema!.required?.includes(key) ?? false) ||
                      rules.some(rule => value.source === rule.if?.properties?.source?.const && rule.then?.required?.includes(key))
                    return (
                      <div className="settings-field" key={key}>
                        <label htmlFor={'plugin-' + pluginId + '-' + key}>{property.title || key}{required ? ' *' : ''}</label>
                        {property.type === 'object' ? (
                          <div className="plugin-config-map-fields">
                            <div className="plugin-config-map-heading"><span>Header name</span><span>Header value</span><span /></div>
                            {Object.entries(current && typeof current === 'object' && !Array.isArray(current) ? current as Record<string, unknown> : {}).map(([name, entryValue]) => (
                              <div className="plugin-config-map-row" key={name}>
                                <input aria-label={`${key} header name`} value={name} onChange={event => {
                                  const nextName = event.target.value
                                  const next = { ...(value[key] as Record<string, unknown> || {}) }
                                  const previous = next[name]
                                  delete next[name]
                                  if (nextName.trim()) next[nextName] = previous
                                  updateField(key, next)
                                }} placeholder="X-Custom-Header" />
                                <input aria-label={`${key} header value`} value={String(entryValue ?? '')} onChange={event => updateField(key, { ...(value[key] as Record<string, unknown> || {}), [name]: event.target.value })} placeholder="Header value" />
                                <button type="button" className="plugin-config-map-remove" aria-label={`Remove ${name}`} title="Remove header" onClick={() => {
                                  const next = { ...(value[key] as Record<string, unknown> || {}) }
                                  delete next[name]
                                  updateField(key, next)
                                }}><Trash2 size={15} /></button>
                              </div>
                            ))}
                            <button type="button" className="plugin-config-map-add" disabled={property.maxProperties !== undefined && Object.keys(current && typeof current === 'object' ? current as object : {}).length >= property.maxProperties} onClick={() => {
                              const next = { ...(value[key] as Record<string, unknown> || {}) }
                              let index = Object.keys(next).length + 1
                              let name = `X-Custom-${index}`
                              while (Object.prototype.hasOwnProperty.call(next, name)) name = `X-Custom-${++index}`
                              next[name] = ''
                              updateField(key, next)
                            }}><Plus size={15} /> Add header</button>
                          </div>
                        ) : property.enum ? (
                          <select id={'plugin-' + pluginId + '-' + key} value={String(current)} onChange={event => {
                            const selected = property.enum!.find(item => String(item) === event.target.value)
                            if (key === 'source') {
                              const next = { ...value, source: selected }
                              delete next.headerName
                              delete next.claimType
                              setJson(JSON.stringify(next, null, 2))
                              setFieldErrors({})
                              setMessage(null)
                            } else {
                              updateField(key, selected)
                            }
                          }}>
                            <option value="">Select…</option>
                            {property.enum.map(item => <option key={String(item)} value={String(item)}>{String(item)}</option>)}
                          </select>
                        ) : property.type === 'boolean' ? (
                          <select id={'plugin-' + pluginId + '-' + key} value={String(current)} onChange={event => updateField(key, event.target.value === 'true')}>
                            <option value="">Select…</option><option value="true">True</option><option value="false">False</option>
                          </select>
                        ) : (
                          <input
                            id={'plugin-' + pluginId + '-' + key}
                            type={property.type === 'number' || property.type === 'integer' ? 'number' : 'text'}
                            value={String(current)}
                            min={property.minimum}
                            max={property.maximum}
                            onChange={event => updateField(key, property.type === 'number' || property.type === 'integer'
                              ? (event.target.value === '' ? '' : Number(event.target.value))
                              : event.target.value)}
                          />
                        )}
                        {property.description && <small>{property.description}</small>}
                        {fieldErrors[key] && <span className="settings-field-error">{fieldErrors[key]}</span>}
                      </div>
                    )
                  })}
                </div>
              ) : (
                <OcelotJsonEditor
                  value={json}
                  onChange={next => {
                    setJson(next)
                    setMessage(null)
                    setFieldErrors({})
                  }}
                  title={pluginId + '.json'}
                  label="PLUGIN CONFIGURATION"
                  ariaLabel={'JSON configuration for ' + (entry.manifest?.name || pluginId)}
                />
              )}

              <div className="settings-savebar">
                <span>{message || (save.error instanceof Error ? save.error.message : onConfigurationChange ? `Changes are applied to this ${scope} draft and saved with the resource.` : onSaveConfiguration ? 'These defaults are used as the starting configuration when this Plugin is bound to a Service or Route.' : 'Saving updates desired configuration only; a new Snapshot and Publication are required before Gateway Nodes apply it.')}</span>
                <button type="button" className="settings-button settings-button--primary" disabled={(!onConfigurationChange && revision < 0) || save.isPending || !json.trim()} onClick={submit}>
                  <Save size={14} />{save.isPending ? 'Saving…' : onConfigurationChange ? `Apply to ${scope}` : onSaveConfiguration ? 'Save default configuration' : 'Save configuration'}
                </button>
              </div>
            </>
          )}
        </div>
      )}
    </article>
  )
}
