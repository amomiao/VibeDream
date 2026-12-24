/** @type {import('tailwindcss').Config} */
export default {
  darkMode: ['class', '[data-theme="dark"]'],
  content: ['./index.html', './src/**/*.{ts,tsx}'],
  theme: {
    extend: {
      colors: {
        brand: {
          DEFAULT: 'var(--vd-accent)',
          hover: 'var(--vd-accent-hover)',
          soft: 'var(--vd-accent-soft)',
        },
        surface: {
          base: 'var(--vd-bg-base)',
          canvas: 'var(--vd-bg-canvas)',
          ribbon: 'var(--vd-bg-ribbon)',
          panel: 'var(--vd-bg-panel)',
          elevated: 'var(--vd-bg-elevated)',
          glass: 'var(--vd-bg-glass)',
        },
        ink: {
          primary: 'var(--vd-text-primary)',
          secondary: 'var(--vd-text-secondary)',
          muted: 'var(--vd-text-muted)',
        },
        line: {
          subtle: 'var(--vd-border-subtle)',
          strong: 'var(--vd-border-strong)',
        },
      },
      boxShadow: {
        glass: 'var(--vd-shadow-glass)',
        node: 'var(--vd-shadow-node)',
        floating: 'var(--vd-shadow-floating)',
      },
    },
  },
  plugins: [],
};
