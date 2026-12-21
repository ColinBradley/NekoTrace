export interface CheckBoxComponent {
    readonly root: HTMLElement;
    readonly input: HTMLInputElement;
}

export function createCheckbox(text: string, onChange: (checked: boolean) => void): CheckBoxComponent {
    const label = document.createElement("label");
    label.className = "inline-control";

    const input = document.createElement("input");
    input.type = "checkbox";
    input.addEventListener("change", () => onChange(input.checked));

    const caption = document.createElement("span");
    caption.textContent = text;

    label.append(input, caption);

    return { input, root: label };
}
