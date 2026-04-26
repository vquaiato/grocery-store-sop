import type { FormEvent, KeyboardEvent } from 'react'

interface ChatComposerProps {
  value: string
  onChange: (value: string) => void
  onSubmit: () => void
  isBusy: boolean
}

export function ChatComposer({ value, onChange, onSubmit, isBusy }: ChatComposerProps) {
  function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    onSubmit()
  }

  function handleKeyDown(event: KeyboardEvent<HTMLTextAreaElement>) {
    if (event.key !== 'Enter') {
      return
    }

    if (event.shiftKey) {
      return
    }

    if (!event.ctrlKey && !event.metaKey) {
      return
    }

    event.preventDefault()
    onSubmit()
  }

  return (
    <form className="composer" onSubmit={handleSubmit}>
      <label htmlFor="chat-input">Ask about the grocery store SOP</label>
      <textarea
        id="chat-input"
        rows={4}
        value={value}
        onChange={(event) => onChange(event.target.value)}
        onKeyDown={handleKeyDown}
        placeholder="Example: What are the opening checklist steps for the manager on duty?"
        disabled={isBusy}
      />
      <div className="composer-actions">
        <span className="hint">Ctrl/Cmd+Enter to send. Shift+Enter for newline.</span>
        <button className="primary-button" type="submit" disabled={isBusy || value.trim().length === 0}>
          {isBusy ? 'Sending...' : 'Send'}
        </button>
      </div>
    </form>
  )
}