import { readFile } from "node:fs/promises";
import { pathToFileURL } from "node:url";

const types = ["bug", "enhancement", "question"];
const areas = [
  ["area:aethernet", /\baethernet\b/i],
  ["area:quests", /\b(?:quests?|main scenario|msq|journal)\b/i],
  ["area:travel", /\b(?:teleport(?:s|ing|ation)?|fast travel|world travel|data center travel|flags?|coordinates)\b/i],
  ["area:settings", /\b(?:settings?|configurations?|preferences?|plugin options?)\b/i],
  ["area:map", /\b(?:maps?|minimap|terrain|waymarks?|location cards?|location names?)\b/i],
];
const sizes = ["complexity:small", "complexity:medium", "complexity:large"];
const relayAuthor = "t3sco";
const relayTitle = /^In-game feedback:\s*/i;
const relayBody = /^Gratis version: (?:\d{1,3}(?:\.\d{1,5}){1,3}|unknown)\r?\n\r?\n/i;

function inferType(title, text) {
  if (/^(?:\[bug\]|bug\s*:|bug report\s*:)/i.test(title)) return "bug";
  if (/^(?:\[(?:feature|enhancement)\]|(?:feature(?: request)?|enhancement)\s*:)/i.test(title)) return "enhancement";
  if (/^(?:\[question\]|question\s*:)/i.test(title)) return "question";

  const signals = [
    ["bug", /\b(?:bug report|crash(?:es|ed|ing)?|regression|steps to reproduce|reproducible|fails? to|stopped working|typo|spelling (?:error|mistake)|do(?:es)?(?:n['’]t| not) work|(?:do(?:es)?(?:n['’]t| not)|won['’]t|cannot|can['’]t) (?:draw|load|open|show|save|create|display|render|appear|send)|(?:broken|incorrect|wrong) (?:text|labels?|icons?|position))\b/i],
    ["enhancement", /(?:^\s*(?:please\s+)?(?:add|introduce|support|rewrite|redesign)\b|\b(?:feature request|would like (?:to|an?|the ability)|(?:can|could|would) you (?:add|support|allow|introduce|make)|please (?:add|support|allow))\b)/im],
    ["question", /^\s*(?:how (?:do|can|should) I|where (?:do|can) I|can I|is there (?:a way|an option|a setting))\b/im],
  ].filter(([, pattern]) => pattern.test(text));
  return signals.length === 1 ? signals[0][0] : null;
}

function inferAreas(title, body) {
  const titleMatches = areas.filter(([, pattern]) => pattern.test(title));
  const matches = titleMatches.length ? titleMatches : areas.filter(([, pattern]) => pattern.test(body));
  return matches.length > 1 ? matches.filter(([label]) => label !== "area:map") : matches;
}

function inferSize(type, title, areaCount) {
  const summary = title.replace(/^(?:\[(?:bug|feature|enhancement)\]|(?:bug(?: report)?|feature(?: request)?|enhancement)\s*:)\s*/i, "");
  if (/^(?:please\s+)?(?:rewrite|replace|redesign|rebuild)\s+(?:(?:the|entire|whole|existing|current|native)\s+){0,5}(?:map (?:renderer|engine|window)|aethernet (?:system|integration)|quest (?:system|integration)|settings(?: system)?|travel (?:system|integration))\b/i.test(summary) ||
      (areaCount > 1 && /^(?:please\s+)?(?:rewrite|redesign|rework|migrate)\b[^.!?\n]*\bacross\b/i.test(summary))) return sizes[2];
  if (/^(?:(?:please\s+)?(?:fix|correct)\s+(?:(?:a|the)\s+)?)?(?:typo|spelling (?:error|mistake)|misspell(?:ed|ing))\b/i.test(summary) ||
      /^(?:please\s+)?(?:rename|reword) (?:the|a|an) (?:button|label|tooltip|setting)\b/i.test(summary)) return sizes[0];
  if (type === "enhancement" && areaCount === 1 && /^(?:please\s+)?(?:add|introduce) (?:a|an|one) (?:(?:new|optional|single) )?(?:setting|toggle|option|button|keyboard shortcut|keybind|filter|column)\b/i.test(summary)) return sizes[1];
  return "needs-scoping";
}

export function suggestLabels(issue) {
  const existing = new Set(issue.labels.map(({ name }) => name));
  const fromGame = issue.user?.login?.toLowerCase() === relayAuthor &&
    relayTitle.test(issue.title) && relayBody.test(issue.body ?? "");
  const title = fromGame ? issue.title.replace(relayTitle, "") : issue.title;
  const body = fromGame ? issue.body.replace(relayBody, "").replace(/^ {4}/gm, "") : (issue.body ?? "");
  const text = `${title}\n${body}`;
  const knownTypes = types.filter((label) => existing.has(label));
  const type = knownTypes.length ? knownTypes[0] : inferType(title, text);
  const knownAreas = areas.filter(([label]) => existing.has(label));
  const proposedAreas = knownAreas.length ? [] : inferAreas(title, body);
  const proposed = [];

  if (fromGame) proposed.push("source:in-game");
  if (!knownTypes.length) proposed.push(type ?? "needs-triage");
  proposed.push(...proposedAreas.map(([label]) => label));
  if (knownTypes.length <= 1 && (type === "bug" || type === "enhancement") && !sizes.some((label) => existing.has(label))) {
    proposed.push(inferSize(type, title, knownAreas.length || proposedAreas.length));
  }
  return proposed.filter((label) => !existing.has(label));
}

export async function triageIssue(eventName, event, env, request = fetch) {
  const manual = eventName === "workflow_dispatch";
  if (!manual && (eventName !== "issues" || event.action !== "opened")) return [];
  const number = String(manual ? event.inputs?.issue_number ?? "" : event.issue?.number ?? "");
  if (!/^[1-9]\d*$/.test(number) || !Number.isSafeInteger(Number(number))) throw new Error("Invalid issue number.");
  if (!/^[a-z\d_.-]+\/[a-z\d_.-]+$/i.test(env.GITHUB_REPOSITORY ?? "") || !env.GH_TOKEN || !env.GITHUB_API_URL) {
    throw new Error("Missing GitHub Actions connection settings.");
  }

  const endpoint = `${env.GITHUB_API_URL}/repos/${env.GITHUB_REPOSITORY}/issues/${number}`;
  const headers = {
    Accept: "application/vnd.github+json",
    Authorization: `Bearer ${env.GH_TOKEN}`,
    "Content-Type": "application/json",
    "X-GitHub-Api-Version": "2026-03-10",
  };
  const response = await request(endpoint, { headers, redirect: "error", signal: AbortSignal.timeout(15000) });
  if (!response.ok) throw new Error(`Reading issue #${number} failed with HTTP ${response.status}.`);
  const issue = await response.json();
  if (issue.state !== "open" || issue.pull_request) return [];

  const labels = suggestLabels(issue);
  const dryRun = manual && String(event.inputs?.dry_run) !== "false";
  if (labels.length && !dryRun) {
    const posted = await request(`${endpoint}/labels`, {
      method: "POST",
      headers,
      redirect: "error",
      signal: AbortSignal.timeout(15000),
      body: JSON.stringify({ labels }),
    });
    if (!posted.ok) throw new Error(`Applying labels to issue #${number} failed with HTTP ${posted.status}.`);
  }

  console.log(`Issue #${number}${dryRun ? " (preview)" : ""}: ${labels.join(", ") || "no new labels"}`);
  return labels;
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  const event = JSON.parse(await readFile(process.env.GITHUB_EVENT_PATH, "utf8"));
  await triageIssue(process.env.GITHUB_EVENT_NAME, event, process.env);
}
