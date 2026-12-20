interface DotNetObjectReference {
    invokeMethodAsync(methodName: string, ...args: unknown[]): Promise<void>;
}

/*
 * Tells .NET whether the system theme is dark, for components that can't follow the theme through CSS.
 * Nothing else needs this module.
 * CSS follows the system through color-scheme, and the trace view detects a change of color-scheme itself.
 */
const systemDarkQuery = matchMedia("(prefers-color-scheme: dark)");

let reportIsDarkChanged: ((isDark: boolean) => void) | undefined;

export function isDark(): boolean {
    return systemDarkQuery.matches;
}

export function registerIsDarkChanged(callback: DotNetObjectReference, methodName: string) {
    reportIsDarkChanged = isDark => void callback.invokeMethodAsync(methodName, isDark);
}

systemDarkQuery.addEventListener("change", () => reportIsDarkChanged?.(isDark()));
