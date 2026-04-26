import type { IngestResponse } from '../types/chat'

interface IngestPanelProps {
  sourcePath: string
  onSourcePathChange: (value: string) => void
  onIngest: () => void
  isBusy: boolean
  ingestResult: IngestResponse | null
}

export function IngestPanel({ sourcePath, onSourcePathChange, onIngest, isBusy, ingestResult }: IngestPanelProps) {
  return (
    <section className="sidebar-card" aria-labelledby="ingest-heading">
      <h2 id="ingest-heading">Ingest</h2>
      <p>Ingest the SOP into the local vector store. Re-running is idempotent unless the source changed.</p>
      <label htmlFor="source-path">Source document path</label>
      <input
        id="source-path"
        className="source-input"
        value={sourcePath}
        onChange={(event) => onSourcePathChange(event.target.value)}
        disabled={isBusy}
      />
      <div className="ingest-actions">
        <span className="hint">Default local path: ../../../../knowledge-base/Grocery_Store_SOP.md</span>
        <button className="secondary-button" type="button" onClick={onIngest} disabled={isBusy || sourcePath.trim().length === 0}>
          {isBusy ? 'Ingesting...' : 'Run Ingest'}
        </button>
      </div>

      {ingestResult ? (
        <dl className="ingest-stats" aria-label="Latest ingest result">
          <div>
            <dt>Chunks</dt>
            <dd>{ingestResult.chunksCreated}</dd>
          </div>
          <div>
            <dt>Records</dt>
            <dd>{ingestResult.recordsPersisted}</dd>
          </div>
          <div className="ingest-path">
            <dt>Vector store</dt>
            <dd>{ingestResult.vectorStorePath}</dd>
          </div>
        </dl>
      ) : null}
    </section>
  )
}