
  const icons = ["sword", "shield", "potion", "scroll"];
  const variants = ["a", "b", "c"];
  const storageKey = "icon-variant-picker";

  const form = document.getElementById("picker");
  const result = document.getElementById("result");
  const status = document.getElementById("status");

  let saved = {};
  try { saved = JSON.parse(localStorage.getItem(storageKey)) || {}; } catch { saved = {}; }

  for (const icon of icons) {
    const fieldset = document.createElement("fieldset");
    const legend = document.createElement("legend");
    legend.innerHTML = `${icon}<span class="pick" id="pick-${icon}"></span>`;
    fieldset.appendChild(legend);

    const row = document.createElement("div");
    row.className = "variants";

    for (const v of variants) {
      const src = `../assets/icons/${icon}-${v}.png`;
      const label = document.createElement("label");
      label.className = "variant";
      label.innerHTML = `
        <input type="radio" name="${icon}" value="${v}">
        <span class="tile">
          <span class="frame"><img src="${src}" width="128" height="128" alt="${icon} variant ${v.toUpperCase()}"></span>
          <span class="name">${v.toUpperCase()}</span>
        </span>`;
      const img = label.querySelector("img");
      img.addEventListener("error", () => {
        const missing = document.createElement("span");
        missing.className = "missing";
        missing.textContent = `${icon}-${v}.png not found`;
        img.replaceWith(missing);
      });
      if (saved[icon] === v) label.querySelector("input").checked = true;
      row.appendChild(label);
    }

    fieldset.appendChild(row);
    form.appendChild(fieldset);
  }

  function choices() {
    const out = {};
    for (const icon of icons) {
      const checked = form.querySelector(`input[name="${icon}"]:checked`);
      out[icon] = checked ? checked.value : null;
    }
    return out;
  }

  function render() {
    const picked = choices();
    const lines = icons.map(icon =>
      picked[icon] ? `${icon}: ${picked[icon].toUpperCase()} (${icon}-${picked[icon]}.png)` : `${icon}: not chosen`);
    result.value = lines.join("\n");
    for (const icon of icons) {
      const el = document.getElementById(`pick-${icon}`);
      el.textContent = picked[icon] ? `— ${picked[icon].toUpperCase()}` : "— not chosen";
      el.classList.toggle("done", !!picked[icon]);
    }
    try { localStorage.setItem(storageKey, JSON.stringify(picked)); } catch { /* storage unavailable */ }
    status.textContent = "";
    status.className = "status";
  }

  form.addEventListener("change", render);

  document.getElementById("copy").addEventListener("click", async () => {
    const remaining = icons.filter(icon => !choices()[icon]);
    const text = result.value;
    let copied = false;
    if (navigator.clipboard && window.isSecureContext) {
      try { await navigator.clipboard.writeText(text); copied = true; } catch { /* fall back below */ }
    }
    if (!copied) {
      result.focus();
      result.select();
      try { copied = document.execCommand("copy"); } catch { copied = false; }
    }
    if (copied) {
      status.textContent = remaining.length
        ? `Copied. Still not chosen: ${remaining.join(", ")}.`
        : "Copied. Paste it back in the chat.";
      status.className = "status ok";
    } else {
      result.select();
      status.textContent = "Could not copy automatically: the text is selected, press Ctrl+C.";
      status.className = "status";
    }
  });

  document.getElementById("reset").addEventListener("click", () => {
    form.reset();
    render();
  });

  render();
