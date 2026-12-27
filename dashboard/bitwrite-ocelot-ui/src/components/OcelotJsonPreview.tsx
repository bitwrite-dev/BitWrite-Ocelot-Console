import { useRef, type ReactNode } from 'react'

function jsonLineTokens(line: string) {
  const tokens: { text: string; kind: 'key' | 'string' | 'number' | 'literal' | null }[] = []
  const pattern = /"(?:\\.|[^"\\])*"(?=\s*:)|"(?:\\.|[^"\\])*"|\\b(?:true|false|null)\b|-?\d+(?:\.\d+)?/g
  let cursor = 0
  for (const match of line.matchAll(pattern)) {
    const index = match.index ?? 0
    if (index > cursor) tokens.push({ text: line.slice(cursor, index), kind: null })
    const value = match[0]
    const isKey = value.startsWith('"') && /^\s*:/.test(line.slice(index + value.length))
    const kind = isKey ? 'key' : value.startsWith('"') ? 'string' : /^(true|false|null)$/.test(value) ? 'literal' : 'number'
    tokens.push({ text: value, kind })
    cursor = index + value.length
  }
  if (cursor < line.length) tokens.push({ text: line.slice(cursor), kind: null })
  return tokens
}

function JsonCodeLines({ json }: { json: string }) {
  return json.split('\n').map((line, lineIndex) => (
    <span className="route-editor-code-line" key={lineIndex}>
      {jsonLineTokens(line).map((token, tokenIndex) => (
        <span className={token.kind ? `route-editor-json-${token.kind}` : undefined} key={tokenIndex}>{token.text}</span>
      ))}
    </span>
  ))
}

export function OcelotJsonPreview({ value, note, className = '', title = 'ocelot.json', label = 'DRAFT PREVIEW' }: {
  value: unknown
  note?: ReactNode
  className?: string
  title?: string
  label?: string
}) {
  const json = typeof value === 'string' ? value : JSON.stringify(value, null, 2)
  return <section className={`route-editor-code-preview ocelot-json-preview ${className}`.trim()}>
    <div className="route-editor-code-header"><span>{label}</span><span>{title}</span></div>
    <pre><JsonCodeLines json={json} /></pre>
    {note && <div className="ocelot-json-preview-note">{note}</div>}
  </section>
}

export function OcelotJsonEditor({ value, onChange, className = '', title = 'configuration.json', label = 'JSON EDITOR', ariaLabel = 'JSON configuration editor' }: {
  value: string
  onChange: (value: string) => void
  className?: string
  title?: string
  label?: string
  ariaLabel?: string
}) {
  const highlightRef = useRef<HTMLPreElement | null>(null)
  return <section className={`route-editor-code-preview ocelot-json-preview ocelot-json-editor ${className}`.trim()}>
    <div className="route-editor-code-header"><span>{label}</span><span>{title}</span></div>
    <div className="ocelot-json-editor-surface">
      <pre ref={highlightRef} aria-hidden="true"><JsonCodeLines json={value} /></pre>
      <textarea
        className="ocelot-json-editor-input"
        aria-label={ariaLabel}
        value={value}
        spellCheck={false}
        autoCapitalize="off"
        autoComplete="off"
        autoCorrect="off"
        wrap="off"
        onChange={event => onChange(event.target.value)}
        onScroll={event => {
          if (highlightRef.current) {
            highlightRef.current.scrollTop = event.currentTarget.scrollTop
            highlightRef.current.scrollLeft = event.currentTarget.scrollLeft
          }
        }}
      />
    </div>
  </section>
}
