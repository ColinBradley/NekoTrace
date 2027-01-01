export interface DropDownOption<T extends string> {
    readonly value: T;
    readonly text: string;
    readonly description: string;
}

export interface DropDownComponent<T extends string> {
    readonly root: HTMLElement;
    setValue(value: T): void;
}

export function createDropDown<T extends string>(
    text: string,
    options: readonly DropDownOption<T>[],
    onChange: (value: T) => void
): DropDownComponent<T> {
    const label = document.createElement("label");
    label.className = "inline-control";

    const caption = document.createElement("span");
    caption.textContent = text;

    const select = document.createElement("select");
    select.title = options.map(o => `${o.text}: ${o.description}`).join("\n");
    select.append(...options.map(o => new Option(o.text, o.value)));
    select.addEventListener("change", () => onChange(options[select.selectedIndex]!.value));

    label.append(caption, select);

    return {
        root: label,
        setValue: value => {
            select.value = value;
        },
    };
}
