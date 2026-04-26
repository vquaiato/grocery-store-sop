import { useEffect, useMemo, useRef } from 'react'
import ReactMarkdown from 'react-markdown'
import remarkGfm from 'remark-gfm'
import type { ChatMessage } from '../types/chat'

interface ChatTranscriptProps {
  messages: ChatMessage[]
  onCitationClick: (citationNumber: number) => void
}

function formatTimestamp(timestamp: string) {
  return new Date(timestamp).toLocaleTimeString([], {
    hour: 'numeric',
    minute: '2-digit',
  })
}

type MdNode = {
  type: string
  value?: string
  url?: string
  children?: MdNode[]
}

function remarkCitations() {
  return (tree: MdNode) => {
    transform(tree)
  }

  function transform(node: MdNode) {
    if (!node.children || node.children.length === 0) {
      return
    }

    const next: MdNode[] = []
    for (const child of node.children) {
      if (child.type === 'text' && typeof child.value === 'string') {
        const parts = child.value.split(/\[(\d+)\]/g)
        for (let i = 0; i < parts.length; i++) {
          const part = parts[i]
          if (part.length === 0) {
            continue
          }

          const isCitationNumber = i % 2 === 1
          if (!isCitationNumber) {
            next.push({ type: 'text', value: part })
            continue
          }

          next.push({
            type: 'link',
            url: `citation://${part}`,
            children: [{ type: 'text', value: `[${part}]` }],
          })
        }
        continue
      }

      transform(child)
      next.push(child)
    }

    node.children = next
  }
}

export function ChatTranscript({ messages, onCitationClick }: ChatTranscriptProps) {
  const endOfMessagesRef = useRef<HTMLDivElement | null>(null)
  const remarkPlugins = useMemo(() => [remarkGfm, remarkCitations], [])

  useEffect(() => {
    endOfMessagesRef.current?.scrollIntoView({ behavior: 'smooth', block: 'end' })
  }, [messages])

  return (
    <section className="chat-transcript" aria-label="Chat transcript" aria-live="polite">
      {messages.map((message) => (
        <article key={message.id} className="message-card" data-role={message.role}>
          <div className="message-meta">
            <strong>{message.role === 'assistant' ? 'Assistant' : 'You'}</strong>
            <span>{formatTimestamp(message.timestamp)}</span>
          </div>
          <div className="message-body">
            <ReactMarkdown
              remarkPlugins={message.role === 'assistant' ? remarkPlugins : [remarkGfm]}
              components={{
                a: ({ href, children }) => {
                  if (message.role === 'assistant' && typeof href === 'string' && href.startsWith('citation://')) {
                    const n = Number(href.slice('citation://'.length))
                    if (Number.isFinite(n)) {
                      return (
                        <button type="button" className="citation-badge" onClick={() => onCitationClick(n)}>
                          {children}
                        </button>
                      )
                    }
                  }

                  return (
                    <a href={href} target="_blank" rel="noreferrer">
                      {children}
                    </a>
                  )
                },
              }}
            >
              {message.content}
            </ReactMarkdown>
          </div>
        </article>
      ))}
      <div ref={endOfMessagesRef} />
    </section>
  )
}