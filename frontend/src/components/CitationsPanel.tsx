import type { Citation } from '../types/chat'

interface CitationsPanelProps {
  citations: Citation[]
  activeCitationNumber: number | null
}

export function CitationsPanel({ citations, activeCitationNumber }: CitationsPanelProps) {
  return (
    <section className="sidebar-card" aria-labelledby="citations-heading">
      <h2 id="citations-heading">Citations</h2>
      {citations.length === 0 ? (
        <p className="empty-state">Citations from the SOP will appear here once you ask a grounded question.</p>
      ) : (
        <ul className="citations-list">
          {citations.map((citation, index) => {
            const number = citation.number ?? index + 1
            const isActive = activeCitationNumber === number
            const primary = citation.headingPath?.trim() ? citation.headingPath : citation.source
            const showSource = Boolean(citation.headingPath?.trim()) && citation.source !== primary
            const scoreText = typeof citation.score === 'number' ? citation.score.toFixed(2) : null

            return (
              <li
                key={`${number}-${citation.source}-${index}`}
                id={`citation-${number}`}
                className={`citation-item${isActive ? ' highlight' : ''}`}
              >
                <div className="citation-row">
                  <p className="citation-source">
                    <span className="citation-number">[{number}]</span> {primary}
                    {citation.startLine ? ` (${citation.startLine}-${citation.endLine ?? citation.startLine})` : ''}
                  </p>
                  {scoreText ? <span className="citation-score">{scoreText}</span> : null}
                </div>
                {showSource ? <p className="citation-source-secondary">{citation.source}</p> : null}
                <p className="citation-snippet">{citation.snippet}</p>
              </li>
            )
          })}
        </ul>
      )}
    </section>
  )
}