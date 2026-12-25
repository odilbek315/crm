import React, { useMemo } from 'react';
import { Link } from 'react-router-dom';
import { parseAiMarkdown, type AiInline } from '../../lib/aiMarkdown';

function Inline({ nodes, onNavigate }: { nodes: AiInline[]; onNavigate?: () => void }) {
  return (
    <>
      {nodes.map((n, i) => {
        if (n.type === 'text') return <React.Fragment key={i}>{n.text}</React.Fragment>;
        if (n.type === 'bold') return <strong key={i} className="font-semibold text-white"><Inline nodes={n.children} onNavigate={onNavigate} /></strong>;
        return <Link key={i} to={n.href} onClick={onNavigate} className="text-sky-300 underline underline-offset-2 hover:text-sky-200">{n.text}</Link>;
      })}
    </>
  );
}

/** AI javobini xavfsiz chizadi (HTML emas — React tugunlari). */
export function AiMarkdown({ text, onNavigate }: { text: string; onNavigate?: () => void }) {
  const blocks = useMemo(() => parseAiMarkdown(text), [text]);
  return (
    <div className="space-y-2 break-words">
      {blocks.map((b, i) => {
        if (b.type === 'p') return (
          <p key={i}>{b.lines.map((l, j) => <React.Fragment key={j}>{j > 0 && <br />}<Inline nodes={l} onNavigate={onNavigate} /></React.Fragment>)}</p>
        );
        if (b.type === 'h') return <p key={i} className="font-semibold text-white"><Inline nodes={b.inline} onNavigate={onNavigate} /></p>;
        if (b.type === 'ul') return (
          <ul key={i} className="list-disc pl-5 space-y-1">{b.items.map((it, j) => <li key={j}><Inline nodes={it} onNavigate={onNavigate} /></li>)}</ul>
        );
        return (
          <ol key={i} start={b.start} className="list-decimal pl-5 space-y-1">{b.items.map((it, j) => <li key={j}><Inline nodes={it} onNavigate={onNavigate} /></li>)}</ol>
        );
      })}
    </div>
  );
}
