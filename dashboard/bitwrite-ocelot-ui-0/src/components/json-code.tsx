import { useMemo } from 'react'
import { Check, CircleAlert } from 'lucide-react'

import { Button } from '@/components/ui/button'

type TokenKind = 'key' | 'string' | 'number' | 'keyword' | 'punct' | 'plain'

interface Token {
  text: string
  kind: TokenKind
}

/** GitHub-ish token colours, light and dark. */
const KIND_CLASS: Record<TokenKind, string> = {
  key: 'text-[#0550ae] dark:text-[#79c0ff]',
  string: 'text-[#0a3069] dark:text-[#a5d6ff]',
  number: 'text-[#0550ae] dark:text-[#79c0ff]',
  keyword: 'text-[#cf222e] dark:text-[#ff7b72]',
  punct: 'text-[#57606a] dark:text-[#8b949e]',
  plain: '',
}

const PUNCTUATION = '{}[],:'

/**
 * A forgiving JSON tokenizer. It highlights whatever it can while the value is
 * still being typed, so invalid input stays readable instead of flashing.
 */
function tokenize(source: string): Token[] {
  const tokens: Token[] = []
  const push = (text: string, kind: TokenKind) => {
    if (text.length > 0) tokens.push({ text, kind })
  }

  let i = 0
  while (i < source.length) {
    const ch = source[i]

    if (/\s/.test(ch)) {
      let j = i + 1
      while (j < source.length && /\s/.test(source[j])) j += 1
      push(source.slice(i, j), 'plain')
      i = j
      continue
    }

    if (ch === '"') {
      let j = i + 1
      while (j < source.length) {
        if (source[j] === '\\') {
          j += 2
          continue
        }
        if (source[j] === '"') {
          j += 1
          break
        }
        j += 1
      }
      const raw = source.slice(i, j)
      // A string followed by a colon is an object key.
      let k = j
      while (k < source.length && /\s/.test(source[k])) k += 1
      push(raw, source[k] === ':' ? 'key' : 'string')
      i = j
      continue
    }

    if (/[0-9-]/.test(ch)) {
      let j = i + 1
      while (j < source.length && /[0-9eE+\-.]/.test(source[j])) j += 1
      push(source.slice(i, j), 'number')
      i = j
      continue
    }

    const keyword = ['true', 'false', 'null'].find((word) => source.startsWith(word, i))
    if (keyword) {
      push(keyword, 'keyword')
      i += keyword.length
      continue
    }

    if (PUNCTUATION.includes(ch)) {
      push(ch, 'punct')
      i += 1
      continue
    }

    push(ch, 'plain')
    i += 1
  }

  return tokens
}

function Highlighted({ source }: { source: string }) {
  const tokens = useMemo(() => tokenize(source), [source])
  return (
    <>
      {tokens.map((token, index) => (
        <span key={index} className={KIND_CLASS[token.kind]}>
          {token.text}
        </span>
      ))}
    </>
  )
}

/** Pretty-print a JSON string when it parses; otherwise show it verbatim. */
function pretty(value: string): string {
  try {
    return JSON.stringify(JSON.parse(value), null, 2)
  } catch {
    return value
  }
}

const SURFACE = 'rounded-md border bg-[#f6f8fa] dark:bg-[#0d1117]'
const HEADER = 'flex items-center justify-between gap-2 border-b bg-[#f6f8fa] px-3 py-1.5 dark:bg-[#161b22]'

/** A read-only, syntax-highlighted JSON block (GitHub code-block styling). */
export function JsonCode({
  value,
  className,
}: {
  value: string | null | undefined
  className?: string
}) {
  if (!value || value.trim() === '') {
    return <span className="text-muted-foreground">—</span>
  }

  return (
    <pre
      className={[
        'max-h-48 overflow-auto p-3 font-mono text-xs leading-5',
        SURFACE,
        className,
      ]
        .filter(Boolean)
        .join(' ')}
    >
      <code>
        <Highlighted source={pretty(value)} />
      </code>
    </pre>
  )
}

/**
 * An editable JSON field that highlights its own contents, GitHub style. The
 * coloured `<pre>` sits behind a transparent textarea, so typing stays natural
 * while the tokens keep their colours.
 */
export function JsonEditor({
  id,
  value,
  onChange,
  placeholder,
  rows = 8,
  className,
  ariaLabel,
}: {
  id?: string
  value: string
  onChange: (value: string) => void
  placeholder?: string
  rows?: number
  className?: string
  ariaLabel?: string
}) {
  const valid = useMemo(() => {
    if (value.trim() === '') return true
    try {
      JSON.parse(value)
      return true
    } catch {
      return false
    }
  }, [value])

  const format = () => {
    try {
      onChange(JSON.stringify(JSON.parse(value), null, 2))
    } catch {
      // Invalid JSON cannot be formatted; the badge already says so.
    }
  }

  const minHeight = `${Math.max(rows, 3) * 1.5}rem`

  return (
    <div className={[SURFACE, 'overflow-hidden', className].filter(Boolean).join(' ')}>
      <div className={HEADER}>
        <div className="flex items-center gap-2 text-xs">
          <span className="font-mono text-muted-foreground">JSON</span>
          {value.trim() === '' ? null : valid ? (
            <span className="inline-flex items-center gap-1 text-[#1a7f37] dark:text-[#3fb950]">
              <Check className="size-3" aria-hidden="true" />
              valid
            </span>
          ) : (
            <span className="inline-flex items-center gap-1 text-[#cf222e] dark:text-[#f85149]">
              <CircleAlert className="size-3" aria-hidden="true" />
              invalid
            </span>
          )}
        </div>
        <Button
          type="button"
          variant="ghost"
          size="sm"
          className="h-6 px-2 text-xs"
          onClick={format}
          disabled={!valid || value.trim() === ''}
        >
          Format
        </Button>
      </div>

      {/*
        The <pre> is in normal flow and defines the box height (growing with the
        content), while the textarea is absolutely positioned on top of it. The
        textarea's text is transparent so the coloured <pre> shows through, but
        it still receives every click and keystroke. This is the standard
        highlighted-textarea technique and works across browsers.
      */}
      <div className="relative">
        <pre
          aria-hidden="true"
          style={{ minHeight }}
          className="pointer-events-none m-0 overflow-hidden whitespace-pre-wrap break-words p-3 font-mono text-xs leading-5"
        >
          <code>
            {value ? (
              <Highlighted source={value} />
            ) : placeholder ? (
              <span className="opacity-50">
                <Highlighted source={placeholder} />
              </span>
            ) : null}
            {'\n'}
          </code>
        </pre>
        <textarea
          id={id}
          aria-label={ariaLabel}
          value={value}
          onChange={(event) => onChange(event.target.value)}
          spellCheck={false}
          autoComplete="off"
          autoCapitalize="off"
          autoCorrect="off"
          className="absolute inset-0 h-full w-full resize-none overflow-hidden whitespace-pre-wrap break-words bg-transparent p-3 font-mono text-xs leading-5 text-transparent caret-[#24292f] outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-ring dark:caret-[#c9d1d9]"
        />
      </div>
    </div>
  )
}
