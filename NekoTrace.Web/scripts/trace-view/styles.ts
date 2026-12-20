/*
 * The whole look of the trace view, assuming nothing of the page around it. Scoped under the element so it
 * cannot leak, and plain selectors and custom properties throughout so a host can override any of it.
 *
 * A canvas takes no CSS, so the properties under "canvas painting" are read by script and applied while
 * drawing. Set them anywhere that cascades to the element; reloadStyle picks them up.
 *
 * Most colours are light-dark() pairs, so the view follows the host's color-scheme.
 */


const STYLE_ELEMENT_ID = "neko-trace-view-styles";

/*
 * Appended to the end of head, so a host overrides by specificity rather than by load order. Not a cascade
 * layer: an unlayered rule beats a layered one whatever its specificity, so a host carrying
 * `* { padding: 0 }` - as NekoTrace's app.css does - would strip the padding out of the whole view.
 *
 * The id is there so a host can find it and take it out.
 */
export function installStyles() {
    if (document.getElementById(STYLE_ELEMENT_ID) !== null) {
        return;
    }

    const style = document.createElement("style");
    style.id = STYLE_ELEMENT_ID;
    style.textContent = STYLES;

    document.head.append(style);
}

const css = (strings: TemplateStringsArray) => strings.raw[0]!;

const STYLES = css`
neko-trace-view {
    /*
     * Canvas painting. These properties are read by script.
     * A colour can be any CSS colour, including a light-dark() pair, because the script has the browser resolve it.
     * The font size has to be a plain px value, because the script reads only the number.
     */
    --neko-trace-font-family: monospace;
    --neko-trace-font-size: 14px;
    --neko-trace-span-error-overlay-color: light-dark(rgba(255, 0, 0, .5), rgba(255, 0, 0, .7));
    --neko-trace-span-parent-overlay-color: light-dark(rgba(0, 0, 0, .12), rgba(255, 255, 255, .2));
    /* The canvas background at part opacity, so it wants changing along with that. */
    --neko-trace-span-child-time-overlay-color: light-dark(rgba(245, 245, 245, .8), rgba(24, 24, 24, .8));
    --neko-trace-span-active-border-color: light-dark(#C2571D, #dd8451);
    --neko-trace-span-hot-border-color: light-dark(#E8590C, #FF8644);
    --neko-trace-span-transition-border-color: light-dark(#4449, #CCC9);
    --neko-trace-span-text-color: light-dark(#111, #FFF);
    --neko-trace-time-offset-text-color: light-dark(#222, #FFF);
    --neko-trace-time-line-color: light-dark(#0006, #FFF6);
    --neko-trace-hover-text-background-color: #000C;
    --neko-trace-hover-text-color: #FFF;
    --neko-trace-zoom-selection-shade-color: light-dark(#0004, #0009);
    --neko-trace-zoom-selection-border-color: light-dark(#000C, #FFFC);
    --neko-trace-scroll-bar-color: light-dark(#0006, #FFF6);
    --neko-trace-scroll-bar-hot-color: light-dark(#000B, #FFFB);
    --neko-trace-minimap-shade-color: light-dark(#0004, #0007);
    --neko-trace-minimap-view-border-color: light-dark(#000C, #FFFC);

    /* One colour per distinct value of the attribute named by data-span-color-selector, in order. */
    --neko-trace-span-colors:
        light-dark(#B5C9A8, #3A4B33), light-dark(#D3C8BB, #61594F), light-dark(#B3C7B9, #3F4F44),
        light-dark(#E8BF9A, #8E5E37), light-dark(#9DC3EA, #004487), light-dark(#9FDCD3, #2A9D8F),
        light-dark(#A6E4FA, #00BFFF), light-dark(#BDBDEB, #4C4C9D), light-dark(#D5EDB8, #A8D676),
        light-dark(#C7A9F0, #5917BC), light-dark(#E0D0A8, #8F7842), light-dark(#D9C2F5, #9B5DE5),
        light-dark(#B3CDE0, #457B9D), light-dark(#E3B5EA, #8F2C9E), light-dark(#E8B0B0, #963F3F);

    /* Ordinary CSS from here down. */
    --neko-trace-canvas-background: light-dark(#F5F5F5, #181818);
    --neko-trace-button-border: 1px solid light-dark(#BBB, #555);
    --neko-trace-copied-color: light-dark(#1A8A3C, #26b050);
    --neko-trace-gap: 1em;

    display: block;
    min-width: 0;
    min-height: 0;

    /*
     * A size container so the layout below can ask about the shape of the box the host gave us rather
     * than the shape of the window. A container query styles descendants and not the container itself,
     * which is why the grid is one level in.
     */
    container-type: size;
    container-name: neko-trace-view;
}

neko-trace-view .trace-view-layout {
    display: grid;
    width: 100%;
    height: 100%;
    grid-template-columns: minmax(0, 1fr);
    grid-template-rows: min-content minmax(0, 1fr) minmax(0, 1fr);
}

/*
 * Wide enough to split down the middle, so the detail panel goes beside the graph rather than under it.
 * The width floor is there because a short narrow box is still wider than it is tall, and halving one
 * leaves a flame graph and an attribute list that are each too narrow to read. Below it they stack, which
 * is what a docked side panel wants whatever its shape.
 *
 * The selectors repeat the element name because a container query does nothing for specificity - written
 * as bare classes these would lose to the rules above whatever order they came in.
 */
@container neko-trace-view (min-aspect-ratio: 1 / 1) and (min-width: 1000px) {
    neko-trace-view .trace-view-layout {
        grid-template-columns: minmax(0, 1fr) minmax(0, 1fr);
        grid-template-rows: min-content minmax(0, 1fr);
    }

    neko-trace-view .trace-view-controls {
        grid-column: 1 / -1;
    }
}

neko-trace-view .trace-view-controls {
    display: flex;
    flex-direction: row;
    align-items: center;
    gap: var(--neko-trace-gap);
    padding: .5em;
}

/* The container that the minimap is placed in and sized against. */
neko-trace-view .trace-view-graph {
    position: relative;
    min-width: 0;
    min-height: 0;
    container-type: size;
    container-name: neko-trace-graph;
}

neko-trace-view .trace-view-canvas {
    display: block;
    width: 100%;
    height: 100%;
    min-width: 0;
    min-height: 0;
    background-color: var(--neko-trace-canvas-background);
    cursor: grab;
    /* Tells the script when color-scheme changes. See COLOR_SCHEME_PROBE_PROPERTY in traceView.ts. */
    column-rule-color: light-dark(#000, #FFF);
    transition: column-rule-color 1ms;
    touch-action: none;
}

    neko-trace-view .trace-view-canvas.panning {
        cursor: grabbing;
    }

    neko-trace-view .trace-view-canvas.scroll-bar-hot {
        cursor: default;
    }

    neko-trace-view .trace-view-canvas.zoom-selecting {
        cursor: col-resize;
    }

/*
 * The script sets --neko-trace-minimap-aspect-ratio to the shape of the trace.
 * A tall trace reaches max-height, and its rows are then squashed to fit.
 */
neko-trace-view .trace-view-minimap {
    position: absolute;
    /* Keeps the minimap clear of the scroll bars at the bottom and right of the canvas. */
    bottom: 1em;
    right: 1em;
    box-sizing: content-box;
    width: 25%;
    min-width: 10em;
    max-width: 30em;
    height: auto;
    max-height: calc(100% / 3);
    aspect-ratio: var(--neko-trace-minimap-aspect-ratio, 1);
    background-color: var(--neko-trace-canvas-background);
    /* An outline, because a border would add to the size. */
    outline: var(--neko-trace-button-border);
    cursor: pointer;
    touch-action: none;
}

    neko-trace-view .trace-view-minimap.panning {
        cursor: grabbing;
    }

    neko-trace-view .trace-view-minimap.zoom-selecting {
        cursor: col-resize;
    }

/* A layer over the canvas and the minimap. The pointer goes through it to what is underneath. */
neko-trace-view .trace-view-tooltip {
    position: absolute;
    inset: 0;
    width: 100%;
    height: 100%;
    pointer-events: none;
}

/* Hides the minimap when its min-width would take up over a third of the graph, or when the graph is only a few rows tall. */
@container neko-trace-graph (width < 30em) or (height < 10em) {
    neko-trace-view .trace-view-minimap {
        display: none;
    }
}

neko-trace-view .trace-view-span-details {
    display: flex;
    flex-direction: column;
    gap: var(--neko-trace-gap);
    padding: 1em;
    overflow: auto;
    min-width: 0;
    min-height: 0;
}

neko-trace-view .span-commands {
    display: flex;
    align-items: center;
    gap: 1ch;
}

    /* Pushed to the end of the bar, away from the links that change what the panel is showing. */
    neko-trace-view .expand-values-button {
        margin-inline-start: auto;
    }

neko-trace-view .events {
    display: flex;
    flex-direction: column;
    gap: .5em;
}

/* --- The definition lists ------------------------------------------------------------------------- */

neko-trace-view .span-info {
    display: grid;
    grid-template-columns: auto minmax(0, 1fr);
    gap: .3em 1em;
    margin: 0;
}

    neko-trace-view .span-info dt {
        font-weight: bold;
        margin: 0;
    }

    neko-trace-view .span-info dd {
        /* Anchors the copy button, which is out of flow and so cannot reach a row's height */
        position: relative;
        margin: 0;
        overflow: hidden;
        white-space: nowrap;
    }

        neko-trace-view :is(.span-info dd:hover, .expanded-values .span-info dd) {
            overflow: visible;
            white-space: pre-wrap;
        }

            neko-trace-view :is(.span-info dd:hover, .expanded-values .span-info dd) .text {
                max-width: none;
                overflow: visible;
                word-break: break-all;
            }

            neko-trace-view :is(.span-info dd:hover, .expanded-values .span-info dd) .multi-line {
                white-space: pre;
            }

neko-trace-view .text {
    display: inline-block;
    max-width: 100%;
    overflow: hidden;
    text-overflow: ellipsis;
    vertical-align: bottom;
}

/* --- Copy and hide buttons ------------------------------------------------------------------------ */

neko-trace-view .copy-button {
    /* Out of flow at the corner of the value, so it neither moves between rows nor sets their height */
    position: absolute;
    inset-block-start: 0;
    inset-inline-end: 0;
    padding: 0.1em .2em;
    font-size: 1em;
    /* The icons must not inherit the whitespace of a value that kept its own line breaks */
    white-space: normal;
    line-height: 0;
    color: inherit;
    background-color: canvas;
    border: var(--neko-trace-button-border);
    border-radius: .2em;
    cursor: pointer;
}

/* A link wearing a button's clothes, since these all navigate rather than act. */
neko-trace-view .icon-button {
    display: inline-block;
    padding: 0.1em .2em;
    line-height: 0;
    vertical-align: middle;
    color: inherit;
    text-decoration: none;
    background-color: canvas;
    border: var(--neko-trace-button-border);
    border-radius: .2em;
    cursor: pointer;
}

neko-trace-view .hide-button {
    margin-inline-start: .5ch;
}

neko-trace-view :is(.copy-button, .icon-button) svg {
    width: 1em;
    height: 1em;
}

neko-trace-view .copy-button .copied-icon,
neko-trace-view .copy-button[data-copied] .copy-icon {
    display: none;
}

neko-trace-view .copy-button[data-copied] .copied-icon {
    display: inline;
    color: var(--neko-trace-copied-color);
}

/*
 * Hidden with opacity rather than display so that the key column doesn't resize while the mouse moves
 * down the list.
 */
neko-trace-view :is(.copy-button, .hide-button) {
    opacity: 0;
}

neko-trace-view :is(
    dt:hover .hide-button,
    dt:has(+ dd:hover) .hide-button,
    dt:hover + dd .copy-button,
    dd:hover .copy-button,
    .copy-button:focus-visible,
    .hide-button:focus-visible
) {
    opacity: 1;
}

/* --- Controls ------------------------------------------------------------------------------------- */

neko-trace-view .inline-control {
    display: flex;
    flex-direction: row;
    align-items: center;
    gap: .5em;
    margin: 0;
}

neko-trace-view .inline-control input[type=checkbox] {
    zoom: 1.3;
    margin: 0;
}

/* --- The tips popover ----------------------------------------------------------------------------- */

neko-trace-view hint {
    cursor: help;
}

neko-trace-view hint-icon {
    anchor-name: --neko-trace-hint;
    display: inline-grid;
    place-items: center;
    width: 1.3em;
    height: 1.3em;
    vertical-align: middle;
    font-size: .85em;
    line-height: 1;
    border: 1px solid currentColor;
    border-radius: 50%;
}

neko-trace-view hint-content {
    display: none;
    position: fixed;
    position-anchor: --neko-trace-hint;
    position-area: bottom;
    position-try-fallbacks: flip-block;
    z-index: 9001;
    padding: .5em;
    white-space: nowrap;
    background-color: canvas;
    border: var(--neko-trace-button-border);
}

    neko-trace-view hint-content ul {
        margin: 0;
        padding-inline-start: 2ch;
    }

    neko-trace-view hint-content h2 {
        margin: 0 0 .3em;
        font-size: 1em;
    }

neko-trace-view hint:hover > hint-content {
    display: block;
}
`;
