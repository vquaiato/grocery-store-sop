import { useEffect, useState } from 'react'
import { apiClient } from '../services/apiClient'
import type { ChatMessage, Citation, IngestResponse, StatusMessage } from '../types/chat'
import { ChatComposer } from '../components/ChatComposer'
import { ChatTranscript } from '../components/ChatTranscript'
import { CitationsPanel } from '../components/CitationsPanel'
import { IngestPanel } from '../components/IngestPanel'
import { StatusBanner } from '../components/StatusBanner'
import { ToolsUsedPanel } from '../components/ToolsUsedPanel'

const defaultSourcePath = '../../../../knowledge-base/Grocery_Store_SOP.md'
const emptyStoreMessage = `I don't have that in the SOP.`

function createMessage(role: ChatMessage['role'], content: string): ChatMessage {
  return {
    id: window.crypto.randomUUID(),
    role,
    content,
    timestamp: new Date().toISOString(),
  }
}

export function ChatPage() {
  const [conversationId] = useState(() => window.crypto.randomUUID())
  const [draft, setDraft] = useState('')
  const [sourcePath, setSourcePath] = useState(defaultSourcePath)
  const [isSending, setIsSending] = useState(false)
  const [isIngesting, setIsIngesting] = useState(false)
  const [citations, setCitations] = useState<Citation[]>([])
  const [toolCalls, setToolCalls] = useState<string[]>([])
  const [ingestResult, setIngestResult] = useState<IngestResponse | null>(null)
  const [activeCitationNumber, setActiveCitationNumber] = useState<number | null>(null)
  const [status, setStatus] = useState<StatusMessage>({
    tone: 'info',
    message: 'Checking backend health...',
  })
  const [messages, setMessages] = useState<ChatMessage[]>([
    createMessage(
      'assistant',
      `Hi! Ask me anything about the store SOP. Tip: try 'what can you help me with?' or 'show me the closing checklist'.`,
    ),
  ])

  function handleCitationClick(citationNumber: number) {
    setActiveCitationNumber(citationNumber)

    window.requestAnimationFrame(() => {
      document
        .getElementById(`citation-${citationNumber}`)
        ?.scrollIntoView({ behavior: 'smooth', block: 'nearest' })
    })

    window.setTimeout(() => {
      setActiveCitationNumber((current) => (current === citationNumber ? null : current))
    }, 1500)
  }

  useEffect(() => {
    let isCancelled = false

    async function loadHealth() {
      try {
        const health = await apiClient.getHealth()

        if (!isCancelled) {
          setStatus({
            tone: 'success',
            message: `${health.service} is running. ${health.notes[0] ?? ''}`.trim(),
          })
        }
      } catch (error) {
        if (!isCancelled) {
          setStatus({
            tone: 'warning',
            message: error instanceof Error
              ? `Backend health check failed: ${error.message}`
              : 'Backend health check failed.',
          })
        }
      }
    }

    void loadHealth()

    return () => {
      isCancelled = true
    }
  }, [])

  async function handleIngest() {
    setIsIngesting(true)
    setStatus({ tone: 'info', message: 'Calling the ingest endpoint...' })

    try {
      const response = await apiClient.ingest({
        sourcePath,
        forceReingest: false,
      })

      setIngestResult(response)
      setStatus({
        tone: 'success',
        message: `${response.message} Chunks: ${response.chunksCreated} Records: ${response.recordsPersisted}`,
      })
    } catch (error) {
      setStatus({
        tone: 'error',
        message: error instanceof Error ? error.message : 'Ingest request failed.',
      })
    } finally {
      setIsIngesting(false)
    }
  }

  async function handleSend() {
    const trimmedDraft = draft.trim()
    if (!trimmedDraft) {
      return
    }

    const userMessage = createMessage('user', trimmedDraft)
    const nextMessages = [...messages, userMessage]

    setMessages(nextMessages)
    setDraft('')
    setIsSending(true)
    setStatus({ tone: 'info', message: 'Sending chat request...' })

    try {
      const response = await apiClient.chat({
        conversationId,
        useTools: true,
        messages: nextMessages.map((message) => ({
          role: message.role,
          content: message.content,
          timestampUtc: message.timestamp,
        })),
      })

      setMessages((currentMessages) => [
        ...currentMessages,
        createMessage('assistant', response.assistantMessage),
      ])
      setCitations(response.citations)
      setToolCalls(response.toolCalls)

      if (response.citations.length === 0 && response.assistantMessage.trim() === emptyStoreMessage) {
        setStatus({
          tone: 'warning',
          message: `It looks like the SOP isn't ingested yet. Run Ingest first.`,
        })
        return
      }

      setStatus({
        tone: 'success',
        message: `Chat response received with status '${response.status}'.`,
      })
    } catch (error) {
      setMessages((currentMessages) => [
        ...currentMessages,
        createMessage('assistant', 'The chat request failed. Start the backend and try again.'),
      ])
      setStatus({
        tone: 'error',
        message: error instanceof Error ? error.message : 'Chat request failed.',
      })
    } finally {
      setIsSending(false)
    }
  }

  return (
    <main className="app-shell">
      <section className="chat-layout">
        <header className="app-header">
          <h1>Grocery Store SOP Assistant</h1>
          <p>
            A lightweight React shell for a multi-turn employee chatbot backed by a .NET 10 Web API.
            The ingest form is prefilled with the backend-ready local path for the provided SOP file.
          </p>
        </header>
        <StatusBanner status={status} />
        <ChatTranscript messages={messages} onCitationClick={handleCitationClick} />
        <ChatComposer value={draft} onChange={setDraft} onSubmit={handleSend} isBusy={isSending} />
      </section>

      <aside className="sidebar">
        <IngestPanel
          sourcePath={sourcePath}
          onSourcePathChange={setSourcePath}
          onIngest={handleIngest}
          isBusy={isIngesting}
          ingestResult={ingestResult}
        />
        <ToolsUsedPanel toolCalls={toolCalls} />
        <CitationsPanel citations={citations} activeCitationNumber={activeCitationNumber} />
      </aside>
    </main>
  )
}