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
    --neko-trace-span-error-overlay-color: light-dark(rgba(255, 112, 104, .9), rgba(180, 42, 44, .9));
    --neko-trace-span-parent-overlay-color: light-dark(rgba(0, 0, 0, .12), rgba(255, 255, 255, .14));
    /* The canvas background at part opacity, so it wants changing along with that. */
    --neko-trace-span-child-time-overlay-color: light-dark(rgba(247, 248, 249, .8), rgba(22, 24, 27, .8));
    --neko-trace-span-active-border-color: light-dark(#B34D14, #EE9A68);
    --neko-trace-span-hot-border-color: light-dark(#D9601A, #FFB589);
    --neko-trace-span-transition-border-color: light-dark(#4449, #CCC9);
    --neko-trace-span-text-color: light-dark(#111, #FFF);
    --neko-trace-time-offset-text-color: light-dark(#5A6370, #98A1AD);
    --neko-trace-time-grid-color: light-dark(#0000000F, #FFFFFF12);
    --neko-trace-time-line-color: light-dark(#0006, #FFF6);
    --neko-trace-hover-text-background-color: #000C;
    --neko-trace-hover-text-color: #FFF;
    --neko-trace-zoom-selection-shade-color: light-dark(#0004, #0009);
    --neko-trace-zoom-selection-border-color: light-dark(#000C, #FFFC);
    --neko-trace-scroll-bar-color: light-dark(#0006, #FFF6);
    --neko-trace-scroll-bar-hot-color: light-dark(#000B, #FFFB);
    --neko-trace-minimap-border-color: light-dark(#B9C0C9, #4A525C);
    --neko-trace-minimap-shade-color: light-dark(#0004, #0007);
    --neko-trace-minimap-view-border-color: light-dark(#000C, #FFFC);

    /*
     * One colour per distinct value of the attribute that spans are coloured by, in order.
     * Each one has to be readable behind the span text.
     * None of them is red, because red marks errors.
     * The first eight are ordered so that neighbours stay distinct to a colour-blind viewer.
     */
    --neko-trace-span-colors:
        light-dark(#8CC3FC, #2266A4), light-dark(#A6E591, #4A7A38), light-dark(#C6A5F7, #693D9C),
        light-dark(#7EE7D9, #09766D), light-dark(#F3A677, #934E1E), light-dark(#92A4FC, #353D9A),
        light-dark(#F9DD73, #86700A), light-dark(#F8A7D4, #A84482), light-dark(#A7E6FB, #2E8097),
        light-dark(#88C598, #2C5F3C), light-dark(#EEC9F3, #9A5BA4), light-dark(#EABB79, #785214),
        light-dark(#C1CCD7, #5C6B7A), light-dark(#79BAE4, #005C86), light-dark(#BBC671, #59610F);
    --neko-trace-span-other-color: light-dark(#D5D9DE, #4A5058);

    /* Ordinary CSS from here down. */
    --neko-trace-canvas-background: light-dark(#F7F8F9, #16181B);
    --neko-trace-button-border: 1px solid light-dark(#B9C0C9, #4A525C);
    --neko-trace-divider-color: light-dark(#DFE3E8, #2B3037);
    --neko-trace-muted-color: light-dark(#5A6370, #98A1AD);
    --neko-trace-error-color: light-dark(#BF2626, #FF8078);
    --neko-trace-accent-color: light-dark(#B34D14, #EE9A68);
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
 * Puts the detail panel beside the graph rather than under it, when the box is wide enough for both.
 * The minimum width is there because a narrow box can still be wider than it is tall.
 * Splitting a narrow box would leave the graph and the panel each too narrow to read.
 *
 * The selectors repeat the element name because a container query does nothing for specificity - written
 * as bare classes these would lose to the rules above whatever order they came in.
 */
@container neko-trace-view (min-aspect-ratio: 1 / 1) and (min-width: 1000px) {
    neko-trace-view .trace-view-layout {
        grid-template-columns: minmax(0, 2fr) minmax(480px, 1fr);
        grid-template-rows: min-content minmax(0, 1fr);
    }

    neko-trace-view .trace-view-controls {
        grid-column: 1 / -1;
    }

    neko-trace-view .trace-view-span-details {
        border-top: 0;
        border-left: 1px solid var(--neko-trace-divider-color);
    }
}

neko-trace-view .trace-view-controls {
    display: flex;
    flex-flow: row wrap;
    align-items: center;
    gap: .4em var(--neko-trace-gap);
    padding: .4em .8em;
    border-block: 1px solid var(--neko-trace-divider-color);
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

    neko-trace-view .trace-view-canvas.minimap-hot {
        cursor: pointer;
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

neko-trace-view .trace-view-span-details {
    display: flex;
    flex-direction: column;
    gap: .8em;
    padding: .8em;
    overflow: auto;
    border-top: 1px solid var(--neko-trace-divider-color);
    min-width: 0;
    min-height: 0;
}

neko-trace-view h2 {
    margin: 0;
    font-size: 1.1em;
    font-weight: 600;
}

neko-trace-view .span-header {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: .3em 1em;
}

    /*
     * Sized to the whole name, so the commands move to a line of their own before the name has to wrap.
     * The large grow factor gives the name the spare room on a line that it shares with the commands.
     * The commands grow too, so that they fill a line of their own.
     */
    neko-trace-view .span-header .name {
        position: relative;
        flex: 999 1 auto;
        min-width: 0;
        max-width: 100%;
        overflow-wrap: break-word;
    }

neko-trace-view .span-commands {
    display: flex;
    flex: 1 1 auto;
    flex-wrap: wrap;
    align-items: center;
    gap: .4em .6em;
    max-width: 100%;
}

neko-trace-view .status-message {
    position: relative;
    padding: .5em .8em;
    border-left: 3px solid var(--neko-trace-divider-color);
    overflow-wrap: anywhere;
}

    neko-trace-view .status-message.error {
        border-color: var(--neko-trace-error-color);
        background-color: color-mix(in srgb, var(--neko-trace-error-color) 10%, transparent);
    }

    neko-trace-view .status-message .text {
        white-space: pre-wrap;
    }

/* --- The legend, shown while no span is active ---------------------------------------------------- */

neko-trace-view .tip {
    margin: 0;
    color: var(--neko-trace-muted-color);
}

neko-trace-view .legend {
    display: grid;
    grid-template-columns: min-content minmax(0, max-content) min-content;
    gap: .35em .7em;
    align-items: center;
    margin: 0;
    padding: 0;
    list-style: none;
}

    neko-trace-view .legend li {
        display: grid;
        grid-column: 1 / -1;
        grid-template-columns: subgrid;
        align-items: center;
    }

    neko-trace-view .legend svg {
        width: 1em;
        height: 1em;
        border-radius: 2px;
    }

    neko-trace-view .legend .text {
        white-space: nowrap;
    }

    neko-trace-view .legend .count {
        color: var(--neko-trace-muted-color);
        font-variant-numeric: tabular-nums;
        text-align: end;
    }

/* --- The events and the links ---------------------------------------------------------------------- */

neko-trace-view .items {
    display: flex;
    flex-direction: column;
    gap: .8em;
    margin: 0;
    padding: 0;
    list-style: none;
}

    neko-trace-view .items li {
        padding-inline-start: .8em;
        border-inline-start: 3px solid var(--neko-trace-divider-color);
    }

/* --- The definition lists ------------------------------------------------------------------------- */

neko-trace-view .span-stats {
    display: flex;
    flex-wrap: wrap;
    gap: .5em 2em;
    margin: 0;
}

    neko-trace-view .span-stats dt {
        margin: 0;
        font-size: .9em;
        font-weight: normal;
        color: var(--neko-trace-muted-color);
    }

    neko-trace-view .span-stats dd {
        position: relative;
        margin: 0;
        /* Room for the copy button beside the value */
        padding-inline-end: 1.6em;
        margin-inline-end: -1.6em;
        overflow: visible;
        font-variant-numeric: tabular-nums;
        white-space: nowrap;
    }

neko-trace-view .span-info {
    display: grid;
    /* Long keys wrap at half the width, so that they always leave room for the values. */
    grid-template-columns: fit-content(50%) minmax(0, 1fr);
    gap: .3em 1.2em;
    margin: 0;
}

    neko-trace-view .span-info dt {
        font-weight: normal;
        color: var(--neko-trace-muted-color);
        margin: 0;
        overflow-wrap: anywhere;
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
                overflow-wrap: anywhere;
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
    display: block;
    height: auto;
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

/* Links that look like buttons, because following one changes the view rather than leaving the page. */
neko-trace-view .command-button {
    display: inline-flex;
    align-items: center;
    gap: .4em;
    padding: .15em .6em;
    white-space: nowrap;
    color: inherit;
    text-decoration: none;
    border: var(--neko-trace-button-border);
    border-radius: .3em;
}

    neko-trace-view .command-button:hover {
        background-color: color-mix(in srgb, currentColor 10%, transparent);
    }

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

neko-trace-view :is(.copy-button, .icon-button, .command-button) svg {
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
    .name:hover .copy-button,
    .status-message:hover .copy-button,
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
    width: 1.1em;
    height: 1.1em;
    margin: 0;
    accent-color: var(--neko-trace-accent-color);
}

/* Grafana gives every select a fixed size, so the width and height are set back to auto. */
neko-trace-view .inline-control select {
    width: auto;
    height: auto;
    padding: .2em .3em;
    font: inherit;
    color: inherit;
    background-color: transparent;
    border: var(--neko-trace-button-border);
    border-radius: .3em;
}

    /*
     * The open list doesn't use the select's transparent background, but its options inherit the text colour.
     * This background keeps that text readable.
     */
    neko-trace-view .inline-control option {
        background-color: light-dark(#FFF, #111316);
    }

neko-trace-view .color-selector {
    margin-inline-start: auto;
}

neko-trace-view .color-selector input {
    width: 20ch;
    padding: .2em .5em;
    font: inherit;
    color: inherit;
    background-color: transparent;
    border: var(--neko-trace-button-border);
    border-radius: .3em;
}

/* --- The tips popover ----------------------------------------------------------------------------- */

neko-trace-view hint {
    display: flex;
    cursor: help;
}

neko-trace-view hint-icon {
    anchor-name: --neko-trace-hint;
    display: block;
    width: 1em;
    height: 1em;
    color: var(--neko-trace-muted-color);
}

    neko-trace-view hint-icon svg {
        display: block;
    }

neko-trace-view hint:hover > hint-icon {
    color: var(--neko-trace-accent-color);
}

neko-trace-view hint-content {
    display: none;
    flex-direction: column;
    gap: .6em;
    position: fixed;
    position-anchor: --neko-trace-hint;
    position-area: bottom span-right;
    position-try-fallbacks: flip-inline, flip-block;
    z-index: 9001;
    width: max-content;
    max-width: 420px;
    padding: 1em;
    background-color: light-dark(#FFF, #111316);
    border: var(--neko-trace-button-border);
    border-radius: .35em;
    box-shadow: 0 6px 20px #0004;
}

    neko-trace-view hint-content ul {
        display: grid;
        gap: .4em;
        margin: 0;
        padding-inline-start: 2ch;
    }

neko-trace-view hint:hover > hint-content {
    display: flex;
}
`;
