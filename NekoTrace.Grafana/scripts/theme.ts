import type { GrafanaTheme } from "./grafana.ts";

/**
 * Builds the CSS that applies a Grafana theme to the page and the viewer.
 * Any custom property of the viewer that isn't set here keeps the viewer's own value.
 */
export function buildThemeStyles(theme: GrafanaTheme): string {
    const { background, border, text, success, error } = theme.colors;

    return `
.nekotrace-page {
    color-scheme: ${theme.isDark ? "dark" : "light"};
    --nekotrace-background: ${background.canvas};
    --nekotrace-border-color: ${border.weak};
    --nekotrace-label-color: ${text.secondary};
    --nekotrace-error-color: ${error.text};
    --nekotrace-link-color: ${text.link};
    --nekotrace-button-background: ${background.secondary};
}

.nekotrace-page.nekotrace-inline {
    --nekotrace-background: ${background.primary};
}

.nekotrace-page neko-trace-view {
    --neko-trace-font-family: ${theme.typography.fontFamilyMonospace};
    --neko-trace-canvas-background: var(--nekotrace-background);
    --neko-trace-span-child-time-overlay-color: color-mix(in srgb, var(--nekotrace-background) 80%, transparent);
    --neko-trace-time-offset-text-color: ${text.primary};
    --neko-trace-time-line-color: ${border.strong};
    --neko-trace-button-border: 1px solid ${border.medium};
    --neko-trace-copied-color: ${success.text};
}
`;
}
