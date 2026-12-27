import { useWorkspaceUiStore } from '@/stores/useWorkspaceUiStore';
import { marked } from 'marked';
import { useEffect, useMemo, useRef, useState } from 'react';

interface MarkdownRendererProps {
  content: string;
  className?: string;
}

const CALLOUT_STYLES: Record<string, { label: string; cls: string }> = {
  NOTE: { label: 'NOTE', cls: 'border-sky-500/60 bg-sky-500/10 text-sky-200' },
  TIP: { label: 'TIP', cls: 'border-emerald-500/60 bg-emerald-500/10 text-emerald-200' },
  IMPORTANT: { label: 'IMPORTANT', cls: 'border-violet-500/60 bg-violet-500/10 text-violet-200' },
  WARNING: { label: 'WARNING', cls: 'border-amber-500/60 bg-amber-500/10 text-amber-200' },
  CAUTION: { label: 'CAUTION', cls: 'border-rose-500/60 bg-rose-500/10 text-rose-200' },
};

function escapeHtml(text: string): string {
  return text
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;')
    .replace(/'/g, '&#39;');
}

function sanitizeRenderedHtml(html: string): string {
  return html
    .replace(/<script[\s\S]*?<\/script>/gi, '')
    .replace(/<iframe[\s\S]*?<\/iframe>/gi, '')
    .replace(/\son[a-z]+\s*=\s*(?:"[^"]*"|'[^']*'|[^\s>]+)/gi, '')
    .replace(/href\s*=\s*(["'])\s*javascript:[^"']*\1/gi, 'href="#"');
}

let mermaidSeq = 1;

function MermaidBlock({ code }: { code: string }) {
  const theme = useWorkspaceUiStore((s) => s.theme);
  const [svg, setSvg] = useState<string>('');
  const [failed, setFailed] = useState(false);
  const idRef = useRef(`vd_mmd_${mermaidSeq++}`);

  useEffect(() => {
    let cancelled = false;
    setFailed(false);

    const renderDiagram = async () => {
      try {
        const mod = await import('mermaid');
        const mermaid = mod.default;
        mermaid.initialize({
          startOnLoad: false,
          securityLevel: 'strict',
          theme: theme === 'dark' ? 'dark' : 'default',
        });
        const uniqueId = `${idRef.current}_${Date.now()}`;
        const out = await mermaid.render(uniqueId, code);
        if (!cancelled) setSvg(out.svg);
      } catch {
        if (!cancelled) setFailed(true);
      }
    };

    void renderDiagram();
    return () => {
      cancelled = true;
    };
  }, [code, theme]);

  if (failed || !svg) {
    return (
      <pre className="rounded-md bg-surface-elevated border border-line-subtle p-2 text-[11px] font-mono overflow-x-auto text-ink-secondary">
        <code>{code}</code>
      </pre>
    );
  }

  return (
    <div
      className="my-1.5 rounded-md bg-surface-base/60 border border-line-subtle p-2 overflow-x-auto flex justify-center [&_svg]:max-w-full [&_svg]:h-auto"
      // biome-ignore lint/security/noDangerouslySetInnerHtml: mermaid rendered with securityLevel:'strict'
      dangerouslySetInnerHTML={{ __html: svg }}
    />
  );
}

type Segment =
  | { type: 'md'; content: string }
  | { type: 'mermaid'; content: string }
  | { type: 'callout'; kind: string; content: string };

function splitContentSegments(raw: string): Segment[] {
  const lines = raw.replace(/\r\n/g, '\n').split('\n');
  const segments: Segment[] = [];
  let mdBuf: string[] = [];

  const flushMd = () => {
    if (mdBuf.length > 0) {
      const joined = mdBuf.join('\n').trim();
      if (joined) segments.push({ type: 'md', content: joined });
      mdBuf = [];
    }
  };

  let i = 0;
  while (i < lines.length) {
    const line = lines[i];

    // Fenced mermaid block
    if (/^```\s*mermaid\s*$/i.test(line.trim())) {
      flushMd();
      const buf: string[] = [];
      i++;
      while (i < lines.length && !/^```\s*$/.test(lines[i].trim())) {
        buf.push(lines[i]);
        i++;
      }
      i++; // skip closing ```
      segments.push({ type: 'mermaid', content: buf.join('\n').trim() });
      continue;
    }

    // GitHub Callout: > [!NOTE|TIP|IMPORTANT|WARNING|CAUTION]
    const calloutMatch = /^>\s*\[!(NOTE|TIP|IMPORTANT|WARNING|CAUTION)\]\s*(.*)$/i.exec(
      line.trim(),
    );
    if (calloutMatch) {
      flushMd();
      const kind = calloutMatch[1].toUpperCase();
      const buf: string[] = [];
      if (calloutMatch[2]) buf.push(calloutMatch[2]);
      i++;
      while (i < lines.length && lines[i].trim().startsWith('>')) {
        buf.push(lines[i].trim().replace(/^>\s?/, ''));
        i++;
      }
      segments.push({ type: 'callout', kind, content: buf.join('\n').trim() });
      continue;
    }

    mdBuf.push(line);
    i++;
  }

  flushMd();
  return segments;
}

/**
 * 宿主级 Markdown 富文本 + Mermaid 图表渲染器：
 * - 支持 GFM 标题、列表、表格、代码块、链接、GitHub Callout
 * - 按需动态加载 mermaid 渲染时序图/状态机/架构子图
 * - 默认过滤脚本与内联事件，保障 WebView2 安全
 */
export function MarkdownRenderer({ content, className = '' }: MarkdownRendererProps) {
  const segments = useMemo(() => splitContentSegments(content || ''), [content]);

  if (!content?.trim()) {
    return null;
  }

  return (
    <div
      className={`vd-markdown space-y-1.5 text-ink-primary leading-relaxed [&_h1]:text-[1.15em] [&_h1]:font-bold [&_h1]:mt-1 [&_h2]:text-[1.06em] [&_h2]:font-bold [&_h2]:mt-1 [&_h3]:text-[1em] [&_h3]:font-semibold [&_ul]:list-disc [&_ul]:pl-4 [&_ol]:list-decimal [&_ol]:pl-4 [&_code]:font-mono [&_code]:text-[0.9em] [&_code]:px-1 [&_code]:py-0.5 [&_code]:rounded [&_code]:bg-surface-elevated [&_pre]:rounded-md [&_pre]:bg-surface-elevated [&_pre]:border [&_pre]:border-line-subtle [&_pre]:p-2 [&_pre]:overflow-x-auto [&_pre_code]:bg-transparent [&_pre_code]:p-0 [&_table]:w-full [&_table]:border-collapse [&_th]:border [&_th]:border-line-subtle [&_th]:bg-surface-elevated [&_th]:px-2 [&_th]:py-1 [&_th]:text-left [&_td]:border [&_td]:border-line-subtle [&_td]:px-2 [&_td]:py-1 [&_blockquote]:border-l-2 [&_blockquote]:border-brand [&_blockquote]:pl-2.5 [&_blockquote]:text-ink-secondary [&_a]:text-brand [&_a]:underline [&_hr]:border-line-subtle ${className}`}
    >
      {segments.map((seg, idx) => {
        if (seg.type === 'mermaid') {
          return <MermaidBlock key={`mmd_${idx}`} code={seg.content} />;
        }

        if (seg.type === 'callout') {
          const style = CALLOUT_STYLES[seg.kind] ?? CALLOUT_STYLES.NOTE;
          const html = sanitizeRenderedHtml(
            marked.parse(seg.content, { gfm: true, breaks: true }) as string,
          );
          return (
            <div
              key={`cal_${idx}`}
              className={`rounded-md border-l-4 px-2.5 py-1.5 text-[0.92em] ${style.cls}`}
            >
              <div className="font-bold text-[0.85em] tracking-wide mb-0.5">{style.label}</div>
              <div
                // biome-ignore lint/security/noDangerouslySetInnerHtml: sanitized marked output
                dangerouslySetInnerHTML={{ __html: html }}
              />
            </div>
          );
        }

        let html = '';
        try {
          html = sanitizeRenderedHtml(
            marked.parse(seg.content, { gfm: true, breaks: true }) as string,
          );
        } catch {
          html = `<p>${escapeHtml(seg.content)}</p>`;
        }
        return (
          <div
            key={`md_${idx}`}
            // biome-ignore lint/security/noDangerouslySetInnerHtml: sanitized marked output
            dangerouslySetInnerHTML={{ __html: html }}
          />
        );
      })}
    </div>
  );
}
