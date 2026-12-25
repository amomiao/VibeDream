import type { CanvasNodeIR } from '@/bridge/contractTypes';
import { resolveLocalAssetUrl } from '@/bridge/ipcBridge';
import { computeMediaLockedSize } from '@/lib/canvasMath';
import { useGraphCanvasStore } from '@/stores/useGraphCanvasStore';
import { Image as ImageIcon, Music, Pause, Play, Video, Volume2, VolumeX } from 'lucide-react';
import { useEffect, useRef, useState } from 'react';

interface MediaFileNodeBodyProps {
  node: CanvasNodeIR;
  zoom?: number;
  onRequestBindFile: (nodeId: string) => void;
}

/**
 * 文件容器多态渲染体：
 * - 外层容器绝不阻断 pointerdown，确保图片/视频/音乐节点均可在画布上顺畅拖拽；
 * - 图片按当前节点显示像素动态分级解锁画质（小窗轻量缩略图 → 拉伸放大自动切换高清/原图）；
 * - 图片/视频默认采用 object-contain 按长边完整展示，不裁切画面。
 */
export function MediaFileNodeBody({ node, zoom = 1, onRequestBindFile }: MediaFileNodeBodyProps) {
  const imageQualityTier = (() => {
    if (node.fileSubKind !== 'image') return undefined;
    const dpr = typeof window !== 'undefined' ? window.devicePixelRatio || 1 : 1;
    const displayPx = Math.max(node.width, node.height) * Math.max(0.5, zoom) * dpr;
    if (displayPx <= 420) return 480;
    if (displayPx <= 860) return 960;
    if (displayPx <= 1500) return 1600;
    return undefined; // 超过 1500px 自动解锁无损原图画质
  })();

  const baseMediaUrl = resolveLocalAssetUrl(node.filePath, imageQualityTier);
  const mediaUrl =
    baseMediaUrl && node.sourceFileHash
      ? `${baseMediaUrl}${baseMediaUrl.includes('?') ? '&' : '?'}v=${node.sourceFileHash.slice(0, 8)}`
      : baseMediaUrl;
  const resizeNode = useGraphCanvasStore((s) => s.resizeNode);
  const lastAutoSizedPathRef = useRef<string | null>(null);

  const applyAuthoritativeSize = (natW: number, natH: number) => {
    if (!node.filePath || natW <= 0 || natH <= 0) return;
    if (lastAutoSizedPathRef.current === node.filePath) return;
    lastAutoSizedPathRef.current = node.filePath;
    // 仅在节点仍为初始默认尺寸 (280x190) 时按素材比例自适应一次，绝不覆盖用户手动拉伸并保存后的尺寸
    const isDefaultSize = Math.abs(node.width - 280) <= 4 && Math.abs(node.height - 190) <= 4;
    if (!isDefaultSize) return;
    const { width, height } = computeMediaLockedSize(natW, natH, 360);
    resizeNode(node.nodeId, width, height);
  };

  const videoRef = useRef<HTMLVideoElement>(null);
  const [videoPlaying, setVideoPlaying] = useState(false);
  const [videoMuted, setVideoMuted] = useState(false);
  const [videoTime, setVideoTime] = useState(0);
  const [videoDuration, setVideoDuration] = useState(0);

  const audioRef = useRef<HTMLAudioElement>(null);
  const waveCanvasRef = useRef<HTMLCanvasElement>(null);
  const [audioPlaying, setAudioPlaying] = useState(false);
  const [audioProgress, setAudioProgress] = useState(0);
  const [audioTime, setAudioTime] = useState(0);
  const [audioDuration, setAudioDuration] = useState(0);
  const [audioPeaks, setAudioPeaks] = useState<number[]>([]);

  useEffect(() => {
    if (node.fileSubKind !== 'audio') return;
    let cancelled = false;

    const buildFallbackPeaks = () => {
      const bars = 48;
      const seed = node.nodeId.split('').reduce((acc, ch) => acc + ch.charCodeAt(0), 0);
      return Array.from({ length: bars }, (_, i) => {
        const v = Math.abs(Math.sin(i * 0.42 + seed) * 0.65 + Math.cos(i * 0.19) * 0.35);
        return Math.max(0.15, Math.min(1, v));
      });
    };

    if (!mediaUrl) {
      setAudioPeaks(buildFallbackPeaks());
      return;
    }

    const decodeRealWaveform = async () => {
      try {
        const resp = await fetch(mediaUrl);
        const buf = await resp.arrayBuffer();
        const audioCtx = new AudioContext();
        const decoded = await audioCtx.decodeAudioData(buf);
        const raw = decoded.getChannelData(0);
        const samples = 52;
        const blockSize = Math.max(1, Math.floor(raw.length / samples));
        const peaks: number[] = [];
        for (let i = 0; i < samples; i++) {
          let max = 0;
          const start = i * blockSize;
          for (let j = 0; j < blockSize; j++) {
            const val = Math.abs(raw[start + j] ?? 0);
            if (val > max) max = val;
          }
          peaks.push(Math.max(0.12, max));
        }
        await audioCtx.close();
        if (!cancelled) setAudioPeaks(peaks);
      } catch {
        if (!cancelled) setAudioPeaks(buildFallbackPeaks());
      }
    };

    void decodeRealWaveform();
    return () => {
      cancelled = true;
    };
  }, [node.fileSubKind, node.nodeId, mediaUrl]);

  useEffect(() => {
    const canvas = waveCanvasRef.current;
    if (!canvas || audioPeaks.length === 0) return;
    const ctx = canvas.getContext('2d');
    if (!ctx) return;

    const w = canvas.width;
    const h = canvas.height;
    ctx.clearRect(0, 0, w, h);

    const barGap = 2;
    const barW = Math.max(2, (w - (audioPeaks.length - 1) * barGap) / audioPeaks.length);
    const playedIdx = Math.floor(audioProgress * audioPeaks.length);

    audioPeaks.forEach((amp, i) => {
      const barH = Math.max(6, amp * (h - 16));
      const x = i * (barW + barGap);
      const y = (h - barH) / 2;
      ctx.fillStyle = i <= playedIdx ? '#f59e0b' : 'rgba(148, 163, 184, 0.48)';
      ctx.beginPath();
      ctx.roundRect(x, y, barW, barH, 2);
      ctx.fill();
    });
  }, [audioPeaks, audioProgress]);

  // Unbound state: Updream minimal centered icon + single hint + crisp solid white pill CTA
  if (!mediaUrl) {
    const labelMap: Record<string, string> = {
      video: '上传视频',
      audio: '上传音频',
      image: '上传图片',
    };
    const hintMap: Record<string, string> = {
      video: '选择本地视频文件',
      audio: '选择本地音频文件',
      image: '选择本地图片文件',
    };
    return (
      <div className="flex-1 w-full flex flex-col items-center justify-center gap-2.5 p-4 text-ink-muted select-none">
        {node.fileSubKind === 'video' ? (
          <Video className="w-6 h-6 opacity-65" />
        ) : node.fileSubKind === 'audio' ? (
          <Music className="w-6 h-6 opacity-65" />
        ) : (
          <ImageIcon className="w-6 h-6 opacity-65" />
        )}
        <span className="text-[11px] text-ink-muted">
          {hintMap[node.fileSubKind] ?? '选择本地文件'}
        </span>
        <button
          type="button"
          onPointerDown={(e) => e.stopPropagation()}
          onClick={() => onRequestBindFile(node.nodeId)}
          style={{ backgroundColor: 'var(--vd-cta-bg)', color: 'var(--vd-cta-fg)' }}
          className="h-7 px-3.5 rounded-full text-[11.5px] font-semibold hover:opacity-90 transition-opacity"
        >
          {labelMap[node.fileSubKind] ?? '选择文件'}
        </button>
      </div>
    );
  }

  if (node.fileSubKind === 'image') {
    return (
      <div className="flex-1 min-h-0 w-full bg-surface-base relative overflow-hidden flex items-center justify-center">
        <img
          src={mediaUrl}
          alt={node.title}
          draggable={false}
          onLoad={(e) => {
            applyAuthoritativeSize(e.currentTarget.naturalWidth, e.currentTarget.naturalHeight);
          }}
          className="w-full h-full object-contain select-none pointer-events-none"
        />
      </div>
    );
  }

  if (node.fileSubKind === 'video') {
    return (
      <div className="flex-1 min-h-0 w-full bg-black relative overflow-hidden">
        <video
          ref={videoRef}
          src={mediaUrl}
          muted={videoMuted}
          playsInline
          preload="metadata"
          onLoadedMetadata={(e) => {
            const v = e.currentTarget;
            setVideoDuration(v.duration);
            applyAuthoritativeSize(v.videoWidth, v.videoHeight);
            if (v.paused && v.currentTime === 0 && v.duration > 0.1) {
              try {
                v.currentTime = Math.min(0.1, v.duration * 0.05);
              } catch {
                // ignore seek error
              }
            }
          }}
          onTimeUpdate={(e) => setVideoTime(e.currentTarget.currentTime)}
          onEnded={() => setVideoPlaying(false)}
          className="w-full h-full object-contain pointer-events-none"
        />
        {!videoPlaying && (
          <button
            type="button"
            onPointerDown={(e) => e.stopPropagation()}
            onClick={(e) => {
              e.stopPropagation();
              void videoRef.current?.play();
              setVideoPlaying(true);
            }}
            className="absolute inset-0 m-auto w-11 h-11 rounded-full bg-black/65 hover:bg-brand text-white flex items-center justify-center backdrop-blur transition-colors"
          >
            <Play className="w-5 h-5 ml-0.5 fill-current" />
          </button>
        )}
        <div
          onPointerDown={(e) => e.stopPropagation()}
          className="absolute bottom-0 inset-x-0 bg-gradient-to-t from-black/85 to-transparent px-2.5 py-1.5 flex items-center gap-2 text-white text-[10px]"
        >
          <button
            type="button"
            onClick={() => {
              const v = videoRef.current;
              if (!v) return;
              if (v.paused) {
                void v.play();
                setVideoPlaying(true);
              } else {
                v.pause();
                setVideoPlaying(false);
              }
            }}
          >
            {videoPlaying ? <Pause className="w-3.5 h-3.5" /> : <Play className="w-3.5 h-3.5" />}
          </button>
          <input
            type="range"
            min={0}
            max={Math.max(1, videoDuration)}
            step={0.1}
            value={videoTime}
            onChange={(e) => {
              const t = Number(e.target.value);
              if (videoRef.current) videoRef.current.currentTime = t;
              setVideoTime(t);
            }}
            className="flex-1 accent-brand h-1"
          />
          <button type="button" onClick={() => setVideoMuted((m) => !m)}>
            {videoMuted ? <VolumeX className="w-3.5 h-3.5" /> : <Volume2 className="w-3.5 h-3.5" />}
          </button>
        </div>
      </div>
    );
  }

  // Audio File Node: outer container allows dragging; only interactive controls stopPropagation
  const fmtTime = (sec: number) => {
    if (!Number.isFinite(sec) || sec < 0) return '0:00';
    const m = Math.floor(sec / 60);
    const s = Math.floor(sec % 60);
    return `${m}:${s < 10 ? '0' : ''}${s}`;
  };

  return (
    <div className="flex-1 min-h-0 w-full bg-surface-elevated p-3 flex flex-col justify-between gap-2">
      <audio
        ref={audioRef}
        src={mediaUrl}
        preload="metadata"
        onLoadedMetadata={(e) => {
          const d = e.currentTarget.duration;
          if (Number.isFinite(d) && d > 0) setAudioDuration(d);
        }}
        onTimeUpdate={(e) => {
          const el = e.currentTarget;
          setAudioTime(el.currentTime);
          if (el.duration > 0) {
            setAudioDuration(el.duration);
            setAudioProgress(el.currentTime / el.duration);
          }
        }}
        onEnded={() => setAudioPlaying(false)}
      />

      <canvas
        ref={waveCanvasRef}
        width={260}
        height={56}
        onPointerDown={(e) => e.stopPropagation()}
        onClick={(e) => {
          const rect = e.currentTarget.getBoundingClientRect();
          const ratio = Math.max(0, Math.min(1, (e.clientX - rect.left) / rect.width));
          const el = audioRef.current;
          if (el && Number.isFinite(el.duration) && el.duration > 0) {
            const nextT = ratio * el.duration;
            el.currentTime = nextT;
            setAudioTime(nextT);
          }
          setAudioProgress(ratio);
        }}
        className="w-full h-14 cursor-pointer rounded-lg bg-surface-base border border-line-subtle"
      />

      <div
        onPointerDown={(e) => e.stopPropagation()}
        className="flex items-center gap-2 text-[10px] font-mono text-ink-secondary"
      >
        <span className="shrink-0">{fmtTime(audioTime)}</span>
        <input
          type="range"
          min={0}
          max={Math.max(0.1, audioDuration)}
          step={0.1}
          value={audioTime}
          onChange={(e) => {
            const t = Number(e.target.value);
            const el = audioRef.current;
            if (el) el.currentTime = t;
            setAudioTime(t);
            if (audioDuration > 0) setAudioProgress(t / audioDuration);
          }}
          className="flex-1 accent-amber-500 h-1 cursor-pointer"
        />
        <span className="shrink-0">{fmtTime(audioDuration)}</span>
      </div>

      <div className="flex items-center justify-between gap-2 text-[11px]">
        <button
          type="button"
          onPointerDown={(e) => e.stopPropagation()}
          onClick={() => {
            const el = audioRef.current;
            if (!el) return;
            if (el.paused) {
              void el.play();
              setAudioPlaying(true);
            } else {
              el.pause();
              setAudioPlaying(false);
            }
          }}
          className="inline-flex items-center gap-1 rounded-full bg-amber-600 hover:bg-amber-500 text-white px-2.5 py-1 font-semibold"
        >
          {audioPlaying ? <Pause className="w-3 h-3" /> : <Play className="w-3 h-3" />}
          {audioPlaying ? '暂停' : '播放'}
        </button>
        <span className="text-[10px] text-ink-muted font-mono truncate">{node.filePath}</span>
      </div>
    </div>
  );
}
