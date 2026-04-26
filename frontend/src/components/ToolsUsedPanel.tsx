interface ToolsUsedPanelProps {
  toolCalls: string[]
}

function getToolLabel(toolName: string) {
  switch (toolName) {
    case 'list_sop_sections':
      return 'List SOP sections'
    case 'get_checklist':
      return 'Get checklist'
    default:
      return toolName
  }
}

export function ToolsUsedPanel({ toolCalls }: ToolsUsedPanelProps) {
  if (toolCalls.length === 0) {
    return null
  }

  return (
    <section className="sidebar-card tools-used" aria-labelledby="tools-used-heading">
      <h2 id="tools-used-heading">Tools used</h2>
      <ul className="tools-list">
        {toolCalls.map((toolName, index) => (
          <li key={`${toolName}-${index}`} className="tool-item">
            {getToolLabel(toolName)}
          </li>
        ))}
      </ul>
    </section>
  )
}

