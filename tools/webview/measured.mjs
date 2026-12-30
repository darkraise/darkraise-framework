// Writes Chrome's boxes into the cases of tests/assets/verification/webview/measured/*.txt.
//
//   node tools/webview/measured.mjs [--check] [NAME.txt]...
//
// A file's first line is the page's head. Each case is one line of HTML, a container of class c, followed by one line for
// each device scale: "@scale" and the border boxes of the container and of every div, i and img in it, as x y width height
// from the container's corner in 1/64 device pixels. An image named WxH.png is that large. To add a case, write its line and
// an empty "@scale" line for each scale. CHROME names the browser (default google-chrome); --check compares and exits 1 on a
// difference.
import { spawn } from "node:child_process";
import { mkdtempSync, readFileSync, readdirSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { dirname, join, resolve } from "node:path";
import { fileURLToPath, pathToFileURL } from "node:url";

const folder = resolve(dirname(fileURLToPath(import.meta.url)), "../../tests/assets/verification/webview/measured");
const names = process.argv.slice(2).filter(a => !a.startsWith("--"));
const check = process.argv.includes("--check");

function within(promise, ms, what) {
  let timer;
  const late = new Promise((_, fail) => (timer = setTimeout(() => fail(new Error(`${what} took over ${ms} ms`)), ms)));
  return Promise.race([promise, late]).finally(() => clearTimeout(timer));
}

async function boxesInPage(scale) {
  await Promise.all(
    [...document.images].map(image => {
      const [, width, height] = /(\d+)x(\d+)\.png/.exec(image.getAttribute("src"));
      const canvas = document.createElement("canvas");
      canvas.width = width;
      canvas.height = height;
      image.src = canvas.toDataURL();
      return image.decode();
    })
  );
  return [...document.querySelectorAll(".c")].map(container => {
    const origin = container.getBoundingClientRect();
    return [container, ...container.querySelectorAll("div, i, img")]
      .map(element => {
        const box = element.getBoundingClientRect();
        return [box.x - origin.x, box.y - origin.y, box.width, box.height].map(v => Math.round(v * 64 * scale) + 0).join(" ");
      })
      .join("; ");
  });
}

// One browser per scale: a scale set through the protocol lays borders out differently.
async function measure(pages, scale, work) {
  const chrome = spawn(
    process.env.CHROME ?? "google-chrome",
    [
      "--headless=new",
      "--no-sandbox",
      "--disable-gpu",
      "--hide-scrollbars",
      "--host-resolver-rules=MAP * ~NOTFOUND",
      `--force-device-scale-factor=${scale}`,
      "--remote-debugging-port=0",
      `--user-data-dir=${join(work, `profile-${scale}`)}`,
      "about:blank",
    ],
    { stdio: ["ignore", "ignore", "pipe"] }
  );
  try {
    const address = await within(
      new Promise((found, fail) => {
        let text = "";
        chrome.on("error", fail);
        chrome.stderr.on("data", data => {
          text += data;
          const match = /ws:\/\/\S+/.exec(text);
          if (match) found(match[0]);
        });
      }),
      60000,
      "starting Chrome"
    );
    const socket = new WebSocket(address);
    await within(new Promise(open => (socket.onopen = open)), 10000, "connecting");
    const waiting = new Map();
    let loaded = () => {};
    let last = 0;
    socket.onmessage = message => {
      const data = JSON.parse(message.data);
      if (data.id) waiting.get(data.id)(data);
      else if (data.method === "Page.loadEventFired") loaded();
    };
    const send = (method, params, sessionId) =>
      within(
        new Promise((done, fail) => {
          waiting.set(++last, answer => (answer.error ? fail(new Error(`${method}: ${answer.error.message}`)) : done(answer.result)));
          socket.send(JSON.stringify({ id: last, method, params, sessionId }));
        }),
        60000,
        method
      );
    const { targetId } = await send("Target.createTarget", { url: "about:blank" });
    const { sessionId } = await send("Target.attachToTarget", { targetId, flatten: true });
    await send("Page.enable", {}, sessionId);
    const metrics = { width: 1300, height: 900, deviceScaleFactor: 0, mobile: false };
    await send("Emulation.setDeviceMetricsOverride", metrics, sessionId);
    const results = [];
    for (const page of pages) {
      const load = new Promise(done => (loaded = done));
      await send("Page.navigate", { url: pathToFileURL(page).href }, sessionId);
      await within(load, 30000, `loading ${page}`);
      const expression = `(${boxesInPage})(${scale})`;
      const answer = await send("Runtime.evaluate", { expression, returnByValue: true, awaitPromise: true }, sessionId);
      if (answer.exceptionDetails) throw new Error(answer.exceptionDetails.exception?.description);
      results.push(answer.result.value);
    }
    socket.close();
    return results;
  } finally {
    if (chrome.exitCode === null && chrome.pid) {
      const gone = new Promise(done => chrome.on("exit", done));
      chrome.kill();
      await gone;
    }
  }
}

const files = (names.length > 0 ? names : readdirSync(folder).filter(name => name.endsWith(".txt"))).map(name => {
  const lines = readFileSync(join(folder, name), "utf8").trimEnd().split("\n");
  const cases = [];
  for (const line of lines.slice(1)) {
    if (line.startsWith("@")) cases.at(-1).scales.set(line.split(" ")[0].slice(1), line);
    else cases.push({ html: line, scales: new Map() });
  }
  return { name, head: lines[0], cases };
});
const work = mkdtempSync(join(tmpdir(), "darkraise-measured-"));
let differences = 0;
try {
  const scales = new Set(files.flatMap(file => file.cases.flatMap(c => [...c.scales.keys()])));
  for (const scale of scales) {
    const some = files.filter(file => file.cases.some(c => c.scales.has(scale)));
    const pages = some.map((file, index) => {
      const page = join(work, `${index}.html`);
      writeFileSync(page, [file.head, ...file.cases.map(c => c.html)].join("\n"));
      return page;
    });
    const measured = await measure(pages, Number(scale), work);
    some.forEach((file, index) =>
      file.cases.forEach((one, n) => {
        const line = `@${scale} ${measured[index][n]}`;
        if (!one.scales.has(scale) || one.scales.get(scale) === line) return;
        differences++;
        if (check) console.log(`${file.name}: ${one.html}\n  was ${one.scales.get(scale)}\n  now ${line}`);
        one.scales.set(scale, line);
      })
    );
  }
  if (!check) {
    for (const file of files) {
      const lines = [file.head, ...file.cases.flatMap(c => [c.html, ...c.scales.values()])];
      writeFileSync(join(folder, file.name), lines.join("\n") + "\n");
    }
  }
  console.log(`${files.reduce((sum, file) => sum + file.cases.length, 0)} cases, ${differences} boxes lines differ`);
} finally {
  rmSync(work, { recursive: true, force: true });
}
process.exit(check && differences > 0 ? 1 : 0);
