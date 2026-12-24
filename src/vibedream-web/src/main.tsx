import { Component, type ErrorInfo, type ReactNode, StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import { App } from './App';
import './index.css';

interface ErrorBoundaryState {
  hasError: boolean;
  message: string;
  stack: string;
}

class RootErrorBoundary extends Component<{ children: ReactNode }, ErrorBoundaryState> {
  state: ErrorBoundaryState = { hasError: false, message: '', stack: '' };

  static getDerivedStateFromError(error: Error): ErrorBoundaryState {
    return {
      hasError: true,
      message: error.message || String(error),
      stack: error.stack ?? '',
    };
  }

  componentDidCatch(error: Error, info: ErrorInfo) {
    console.error('[VibeDream Fatal Render Error]', error, info);
  }

  render() {
    if (this.state.hasError) {
      return (
        <div
          style={{
            height: '100vh',
            width: '100vw',
            background: '#0F1219',
            color: '#F1F5F9',
            padding: '32px',
            fontFamily: 'Segoe UI, Microsoft YaHei, monospace',
            overflow: 'auto',
          }}
        >
          <h1 style={{ fontSize: '18px', fontWeight: 700, color: '#F87171', marginBottom: '12px' }}>
            VibeDream 前端渲染异常
          </h1>
          <pre
            style={{
              background: '#171C26',
              border: '1px solid rgba(248,113,113,0.4)',
              borderRadius: '10px',
              padding: '16px',
              whiteSpace: 'pre-wrap',
              fontSize: '12px',
              lineHeight: 1.6,
            }}
          >
            {this.state.message}
            {'\n\n'}
            {this.state.stack}
          </pre>
          <button
            type="button"
            onClick={() => window.location.reload()}
            style={{
              marginTop: '16px',
              background: '#4F8CFF',
              color: '#fff',
              border: 'none',
              borderRadius: '8px',
              padding: '8px 16px',
              cursor: 'pointer',
              fontSize: '13px',
            }}
          >
            重新加载界面
          </button>
        </div>
      );
    }

    return this.props.children;
  }
}

const root = document.getElementById('root');
if (root) {
  createRoot(root).render(
    <StrictMode>
      <RootErrorBoundary>
        <App />
      </RootErrorBoundary>
    </StrictMode>,
  );
}
