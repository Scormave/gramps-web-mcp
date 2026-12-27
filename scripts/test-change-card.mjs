// Runs the change card's script the way an app does, with a small stand-in for the browser's page:
// the app answers ui/initialize, names the tool in the host context, and only then sends the result.
// Usage: node scripts/test-change-card.mjs
import { readFileSync, readdirSync } from "node:fs";
import { test } from "node:test";
import assert from "node:assert/strict";
import vm from "node:vm";

const resources = new URL("../GrampsWeb.Mcp/Resources/", import.meta.url);
const read = path => readFileSync(new URL(path, resources), "utf8");
const languages = Object.fromEntries(readdirSync(new URL("CardLanguages/", resources))
  .filter(file => file.endsWith(".json"))
  .map(file => [file.slice(0, -5), JSON.parse(read("CardLanguages/" + file))]));
const html = read("ChangeCard.html");
// As ChangeCard in Tools/McpApps.cs fills it in.
const script = /<script>([\s\S]*)<\/script>/.exec(html)[1]
  .replace("__CARD_LANGUAGES__", () => JSON.stringify(languages))
  .replace("__CARD_LANGUAGE__", "null");

class Element {
  constructor(tag) {
    Object.assign(this, { tag, children: [], dataset: {}, className: "", hidden: false, scrollTop: 0, own: "" });
    this.style = { setProperty() {} };
    this.classList = { toggle() {}, add() {}, remove() {} };
  }
  get textContent() { return this.own + this.children.map(c => c.textContent ?? String(c)).join(" "); }
  set textContent(value) { this.children = []; this.own = String(value); }
  get childElementCount() { return this.children.length; }
  append(...nodes) { this.children.push(...nodes); }
  replaceChildren(...nodes) { this.own = ""; this.children = nodes; }
  setAttribute(name, value) { this[name] = value; }
  addEventListener() {}
  removeAttribute() {}
  contains() { return false; }
  querySelectorAll() { return []; }
  getBoundingClientRect() { return { width: 680, height: 84 }; }
}

function open({ toolInfo, locale = "en-US" }) {
  const ids = Object.fromEntries([...html.matchAll(/<\w+[^>]*\bid="([\w-]+)"/g)].map(m => [m[1], new Element(m[1])]));
  const sent = [];
  let listener;
  const parent = { postMessage: message => sent.push(message) };
  const page = {
    document: {
      documentElement: new Element("html"), head: new Element("head"), activeElement: null,
      getElementById: id => ids[id] ?? null, createElement: tag => new Element(tag)
    },
    navigator: { language: locale },
    ResizeObserver: class { observe() {} },
    localStorage: { getItem: () => null, setItem() {} },
    addEventListener: (type, handler) => { if (type === "message") listener = handler; },
    parent, Intl, setTimeout, clearTimeout, console
  };
  page.window = page;
  vm.runInNewContext(script, page);
  const post = message => listener({ source: parent, data: { jsonrpc: "2.0", ...message } });
  const settle = () => new Promise(resolve => setImmediate(resolve));
  return {
    ids, sent,
    async initialize() {
      const request = sent.find(m => m.method === "ui/initialize");
      post({ id: request.id, result: { hostCapabilities: {}, hostContext: { theme: "dark", locale, toolInfo } } });
      await settle();
    },
    async result(structuredContent) {
      post({
        method: "ui/notifications/tool-result",
        params: { content: [], structuredContent, _meta: { "gramps-web-mcp/token": "token" } }
      });
      await settle();
    }
  };
}

const KINDS = { create_records: "create", delete_records: "delete", merge_records: "merge", undo_change: "undo" };
const record = {
  index: 0, class: "Event", title: "Residence", key: "home", path: "events[0]",
  details: [{ field: "date", text: "1795" }, { field: "place", links: [{ label: "Somewhere", new: false }] }]
};

test("a card that cannot be drawn says so", async () => {
  const card = open({ toolInfo: { id: 1, tool: { name: "create_records" } } });
  Object.defineProperty(card.ids.intro, "textContent", { set() { throw new Error("broken"); } });
  await card.initialize();
  assert.equal(card.ids.status.textContent, languages.en.failed + "broken");
});

for (const [tool, kind] of Object.entries(KINDS)) {
  for (const named of [true, false]) {
    for (const locale of Object.keys(languages)) {
      test(`${tool} in ${locale}, the app ${named ? "names" : "does not name"} the tool`, async () => {
        const card = open({ toolInfo: named ? { id: 1, tool: { name: tool } } : undefined, locale });
        await card.initialize();
        assert.equal(card.ids.status.textContent.includes(languages[locale].preparing), true, card.ids.status.textContent);
        assert.ok(card.sent.some(m => m.method === "ui/notifications/initialized"), "the card never got ready");

        await card.result({
          status: "pending", tool, kind, count: 1, message: "", createdTag: kind === "create" ? "MCP" : undefined,
          records: [record]
        });
        assert.match(card.ids.records.textContent, /Residence/);
        assert.equal(card.ids.heading.textContent, languages[locale].kinds[kind].heading);
        assert.equal(card.ids.save.textContent, languages[locale].kinds[kind].primary);
        assert.equal(card.ids.buttons.hidden, false);
        assert.equal(card.ids.intro.textContent.includes("MCP"), kind === "create");
      });
    }
  }
}
