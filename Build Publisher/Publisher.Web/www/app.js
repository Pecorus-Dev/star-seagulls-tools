"use strict";
const $ = (id) => document.getElementById(id);
const token =
  location.hash.slice(1) || sessionStorage.getItem("publisher-session") || "";
if (location.hash) {
  sessionStorage.setItem("publisher-session", token);
  history.replaceState(null, "", "/");
}
const titles = [
  "Origine des sources",
  "Sélection des sources",
  "Contenu du patch",
  "Version et notes",
  "Vérifier et préparer",
  "Paquet conservé",
];
const decisions = {
  review: "À examiner",
  shared: "Inclus",
  exclude: "Exclu",
  preserve: "Préserver",
};
let state,
  signature = "",
  pending = false,
  stopped = false,
  selected = new Set(),
  pathFilter = "",
  decisionFilter = "working";
let notesDirty = false;
let followLogs = true,
  updatingLog = false,
  latestLogLines = [];
const atLogEnd = () =>
  $("log").scrollHeight - $("log").scrollTop - $("log").clientHeight <= 8;
function pauseJournal() {
  followLogs = false;
  $("follow-log").hidden = false;
}
$("log").addEventListener("scroll", () => {
  if (!updatingLog && !atLogEnd()) pauseJournal();
});
$("log").addEventListener(
  "wheel",
  (e) => {
    if (e.deltaY < 0) pauseJournal();
  },
  { passive: true },
);
$("log").addEventListener("pointerdown", pauseJournal);
$("log").addEventListener("keydown", (e) => {
  if (e.key !== "Tab") pauseJournal();
});
$("log").addEventListener("select", () => {
  if (!updatingLog && $("log").selectionStart !== $("log").selectionEnd)
    pauseJournal();
});
$("follow-log").addEventListener("click", () => {
  followLogs = true;
  updateJournal(latestLogLines);
  $("log").setSelectionRange($("log").value.length, $("log").value.length);
  $("log").scrollTop = $("log").scrollHeight;
  $("follow-log").hidden = true;
});
function updateJournal(lines) {
  latestLogLines = lines;
  // Freeze the displayed buffer while reading/copying. Incoming logs remain in state.
  // This also avoids losing the viewed line when the rolling server buffer is trimmed.
  if (!followLogs) return;
  const log = $("log"),
    value = lines.join("\n");
  if (log.value === value) return;
  updatingLog = true;
  log.value = value;
  log.scrollTop = log.scrollHeight;
  updatingLog = false;
}
let lastStep = -1;
let pollTask;
let versionAvailable = null;
let showArchivedDrafts = false,
  draftNameTarget = null;
let pendingResume = null;
let autoSaveTimer,
  autoSavePromise,
  savingEdits = false;
let lastStoredFields = "";
$("save-draft").addEventListener("click", async () => {
  await stash(true);
});
$("main").addEventListener("input", scheduleDraftSave);
$("main").addEventListener("change", scheduleDraftSave);
function scheduleDraftSave() {
  if (
    !state ||
    state.home ||
    state.viewingRetained ||
    ![1, 3].includes(state.draft.step)
  )
    return;
  clearTimeout(autoSaveTimer);
  autoSaveTimer = setTimeout(saveVisibleDraft, 700);
}
async function saveVisibleDraft() {
  if (!state || state.home || state.viewingRetained || stopped) return;
  if (state.busy || pending) {
    scheduleDraftSave();
    return;
  }
  const data = editingFields();
  if (!data || JSON.stringify(data) === lastStoredFields) return;
  const sent = JSON.stringify(data);
  savingEdits = true;
  autoSavePromise = send("stash", data);
  try {
    if (await autoSavePromise) lastStoredFields = sent;
  } finally {
    savingEdits = false;
    autoSavePromise = null;
  }
  if (JSON.stringify(editingFields()) !== sent) scheduleDraftSave();
}
window.addEventListener("pagehide", () => {
  const data = editingFields();
  if (!data || state?.busy || pending || stopped || state.viewingRetained)
    return;
  fetch("/api/command", {
    method: "POST",
    keepalive: true,
    headers: {
      Authorization: "Bearer " + token,
      "Content-Type": "application/json",
    },
    body: JSON.stringify({ action: "stash", data }),
  }).catch(() => {});
});
$("drafts").addEventListener("click", async () => {
  if (state.viewingRetained && !(await send("return"))) return;
  if (await stash()) await send("home");
});
function nameDraft(id = null) {
  $("draft-name-error").hidden = true;
  draftNameTarget = id;
  $("draft-name-title").textContent = id
    ? "Renommer le brouillon"
    : "Nouvelle publication";
  $("draft-name-submit").textContent = id ? "Enregistrer" : "Commencer";
  $("draft-name").value = id
    ? state.savedPreparations.find((p) => p.id === id).name
    : "Nouvelle publication";
  $("draft-name-dialog").showModal();
}
$("draft-name-cancel").addEventListener("click", () =>
  $("draft-name-dialog").close(),
);
$("draft-name-form").addEventListener("submit", async (e) => {
  e.preventDefault();
  const action = draftNameTarget ? "rename-draft" : "new";
  if (
    await send(action, { id: draftNameTarget, name: $("draft-name").value })
  ) {
    $("draft-name-dialog").close();
    if (action === "new") {
      pendingResume = null;
      if (!state.sourcesConfigured) showSourceSettings();
      else await ensureSourceAccess();
    }
  } else {
    $("draft-name-error").textContent =
      state.error || "Enregistrement impossible.";
    $("draft-name-error").hidden = false;
  }
});
$("patch-publications-close").addEventListener("click", () =>
  $("patch-publications-dialog").close(),
);
async function resumePreparation(id, edit = false) {
  const saved = state.savedPreparations.find((p) => p.id === id);
  const action = saved?.resumeKind === "recover" ? "recover-draft" : "resume";
  if (await send(action, { id, edit })) {
    pendingResume = null;
    await ensureSourceAccess();
  } else if (
    !state.resumption &&
    ["authentication", "permission"].includes(state.errorKind)
  ) {
    pendingResume = { id, edit };
    showConnection();
    selectAccessTab(false);
  }
}
function showSourceSettings() {
  if (state.busy || state.viewingRetained) return;
  $("settings-menu").open = false;
  $("source-settings-fields").replaceChildren();
  origins(
    $("source-settings-fields"),
    state.home ? state.sourcePreferences : state.draft,
  );
  $("sources-remember").checked = state.home || !state.sourcesConfigured;
  $("sources-remember").disabled = state.home;
  $("source-settings-error").hidden = true;
  $("source-settings-dialog").showModal();
}
$("source-settings").addEventListener("click", showSourceSettings);
$("source-settings-close").addEventListener("click", () =>
  $("source-settings-dialog").close(),
);
$("source-settings-form").addEventListener("submit", async (e) => {
  e.preventDefault();
  const baselineMode = document.querySelector(
    "[name=baselineMode]:checked",
  ).value;
  const candidateMode = document.querySelector(
    "[name=candidateMode]:checked",
  ).value;
  if (
    !state.home &&
    state.sourcesVerified &&
    (baselineMode !== state.draft.baselineMode ||
      candidateMode !== state.draft.candidateMode) &&
    !(await confirmAction(
      "Modifier les sources ?",
      "Les calculs et la validation de cette préparation seront à refaire. Les exports déjà conservés resteront disponibles.",
    ))
  )
    return;
  if (
    await send("source-settings", {
      baselineMode,
      candidateMode,
      remember: $("sources-remember").checked,
      confirmChange: true,
    })
  ) {
    $("source-settings-dialog").close();
    if (!state.home && state.draft.step === 1) await ensureSourceAccess();
  } else {
    $("source-settings-error").textContent = state.error;
    $("source-settings-error").hidden = false;
  }
});
async function ensureSourceAccess() {
  if (
    state.home ||
    state.draft.step > 1 ||
    (state.draft.baselineMode !== "forgejo" &&
      state.draft.candidateMode !== "forgejo")
  )
    return;
  const ok = state.connected
    ? state.targetValidated || (await send("load-source-target"))
    : state.connection &&
      (await send("connect", {
        server: state.connection.server,
        user: state.accountLogin,
        token: state.sourceMode !== "password",
        secret: "",
        remember: false,
      }));
  if (
    !ok &&
    !["network", "timeout", "tls", "server", "cancelled"].includes(
      state.errorKind,
    )
  ) {
    showConnection();
    selectAccessTab(false);
  }
}
async function showPatchPublications() {
  if (!(await send("patch-publications"))) {
    if (
      ["publication-access-required", "authentication", "permission"].includes(
        state.errorKind,
      )
    ) {
      showConnection();
      selectAccessTab(true);
    }
    return;
  }
  const list = $("patch-publications-list");
  list.replaceChildren();
  if (!state.patchPublications.length)
    list.append(node("p", "Aucune publication trouvée dans le dépôt Patch."));
  for (const release of state.patchPublications) {
    const item = card(list, release.tag + " — " + release.title);
    item.append(
      node("p", new Date(release.publishedAt).toLocaleString("fr-FR"), {
        className: "muted",
      }),
    );
    item.append(node("p", release.notes, { className: "release-notes" }));
  }
  $("patch-publications-dialog").showModal();
}
$("reading-scale").addEventListener("change", async () => {
  const scale = Number($("reading-scale").value);
  if (state.viewingRetained || (await stash()))
    await send("display", { scale });
});
$("packages").addEventListener("click", async () => {
  if (!(await stash()) || !(await send("packages"))) return;
  drawPackages();
  $("package-dialog").showModal();
});
function drawPackages() {
  const list = $("package-list");
  list.replaceChildren();
  if (!state.catalog.length)
    list.append(
      node("p", "Aucun paquet disponible dans le dossier de sortie courant."),
    );
  for (const p of state.catalog) {
    const item = card(list, p.version);
    const associated = state.savedPreparations.find(
      (d) => !d.archived && d.packageDirectory === p.directory,
    );
    if (associated)
      item.append(
        button("Modifier le brouillon associé", async () => {
          $("package-dialog").close();
          await resumePreparation(associated.id, true);
        }),
      );
    add(
      item,
      node("p", "Build " + p.build, { className: "muted" }),
      button("Consulter", async () => {
        if (await send("open-package", { directory: p.directory }))
          $("package-dialog").close();
      }),
      button("Archiver l’export local", async () => {
        if (
          !(await confirmAction(
            "Archiver cet export ?",
            "L’export local sera déplacé dans les archives et sa version pourra être préparée à nouveau. Vous pourrez le restaurer. Aucune publication distante ne sera modifiée.",
          ))
        )
          return;
        if (
          await send("archive-export", {
            directory: p.directory,
            output: state.draft.output,
          })
        ) {
          await send("packages");
          drawPackages();
        }
      }),
    );
  }
  for (const archived of state.exportArchives || []) {
    const item = card(list, archived.version + " — archive locale");
    item.append(
      button("Restaurer l’export", async () => {
        if (await send("restore-export", { id: archived.id })) {
          await send("packages");
          drawPackages();
        }
      }),
    );
  }
}
$("close-packages").addEventListener("click", () =>
  $("package-dialog").close(),
);
$("forget").addEventListener("click", () => send("forget"));
for (const id of ["cancel-operation", "cancel-access"])
  $(id).addEventListener("click", async () => {
    $(id).disabled = true;
    try {
      await request("cancel", {});
    } catch (e) {
      showError(e.message);
    }
  });
function node(tag, text, props = {}) {
  const n = document.createElement(tag);
  if (text !== null && text !== undefined) n.textContent = text;
  Object.assign(n, props);
  return n;
}
function add(parent, ...children) {
  for (const child of children) if (child) parent.append(child);
  return parent;
}
function button(text, action, className = "") {
  const b = node("button", text, { type: "button", className });
  b.addEventListener("click", action);
  return b;
}
function field(parent, label, id, value = "", type = "text") {
  const box = node("div", null, { className: "field" });
  add(box, node("label", label, { htmlFor: id }));
  const input = node(type === "textarea" ? "textarea" : "input", null, {
    id,
    value,
  });
  if (type !== "textarea") input.type = type;
  add(box, input);
  add(parent, box);
  return input;
}
function check(parent, text, id, checked = false) {
  const label = node("label", null, { className: "check" });
  const input = node("input", null, { type: "checkbox", id, checked });
  add(label, input, document.createTextNode(text));
  parent.append(label);
  return input;
}
function card(parent, title) {
  const c = node("div", null, { className: "card" });
  if (title) c.append(node("h2", title));
  parent.append(c);
  return c;
}
function select(id, options, value, disabled = false) {
  const s = node("select", null, { id, disabled });
  s.append(node("option", "Choisir…", { value: "" }));
  for (const o of options)
    s.append(node("option", o.label, { value: String(o.value) }));
  s.value = String(value || "");
  return s;
}
function bytes(n) {
  return (
    new Intl.NumberFormat("fr-FR", { maximumFractionDigits: 2 }).format(
      n / (n >= 1048576 ? 1048576 : n >= 1024 ? 1024 : 1),
    ) + (n >= 1048576 ? " Mo" : n >= 1024 ? " Ko" : " octets")
  );
}
async function request(path, data) {
  const response = await fetch("/api/" + path, {
    method: data === undefined ? "GET" : "POST",
    headers: {
      Authorization: "Bearer " + token,
      "Content-Type": "application/json",
    },
    body: data === undefined ? undefined : JSON.stringify(data),
    cache: "no-store",
  });
  const text = await response.text();
  const body = text ? JSON.parse(text) : {};
  if (!response.ok)
    throw new Error(
      body.error ||
        (response.status === 401
          ? "Cette session a expiré. Rouvrez Publisher depuis son icône Windows."
          : "Requête refusée."),
    );
  return body;
}
async function send(action, data = {}) {
  if (pending || state?.busy || stopped) return false;
  pending = true;
  try {
    const r = await fetch("/api/command", {
      method: "POST",
      headers: {
        Authorization: "Bearer " + token,
        "Content-Type": "application/json",
      },
      body: JSON.stringify({ action, data }),
    });
    if (!r.ok) {
      const b = await r.json();
      throw new Error(b.error || "Commande refusée.");
    }
    if (pollTask) await pollTask;
    do {
      await poll();
      if (state.busy) await new Promise((resolve) => setTimeout(resolve, 150));
    } while (state.busy && !stopped);
    return !state.error;
  } catch (e) {
    showError(e.message);
    return false;
  } finally {
    pending = false;
  }
}
function editingFields() {
  if (!state || state.home || state.resumption) return null;
  const d = state.draft;
  if (d.step === 1 && state.sourcesVerified) return null;
  if (d.step === 1)
    return {
      baselineRef:
        $("baseline-ref") && !$("baseline-ref").disabled
          ? $("baseline-ref").value
          : d.baselineRef,
      releaseId:
        $("release-ref") && !$("release-ref").disabled
          ? Number($("release-ref").value || 0)
          : d.releaseId,
      baselineLocal: $("baseline-local")?.value ?? d.baselineLocal,
      candidateLocal: $("candidate-local")?.value ?? d.candidateLocal,
    };
  if (d.step === 3 && !$("version")) return null;
  if (d.step === 3)
    return {
      version: $("version").value,
      notes: $("notes").value,
      output: $("output").value,
      previous: $("previous").value,
      first: $("first").checked,
      minLauncher: Number($("min-launcher").value),
    };
  return null;
}
async function stash(force = false) {
  clearTimeout(autoSaveTimer);
  if (autoSavePromise) await autoSavePromise;
  const data = editingFields();
  if (state.viewingRetained || (!data && !force)) return true;
  savingEdits = true;
  try {
    const ok = await send("stash", data || {});
    if (ok) lastStoredFields = JSON.stringify(data);
    return ok;
  } finally {
    savingEdits = false;
  }
}
async function go(step) {
  if (
    state.sourcesEditing &&
    (($("baseline-ref")?.value ?? state.draft.baselineRef) !==
      state.draft.baselineRef ||
      Number($("release-ref")?.value ?? state.draft.releaseId) !==
        state.draft.releaseId ||
      ($("baseline-local")?.value ?? state.draft.baselineLocal) !==
        state.draft.baselineLocal ||
      ($("candidate-local")?.value ?? state.draft.candidateLocal) !==
        state.draft.candidateLocal) &&
    !(await confirmAction(
      "Quitter la modification des sources ?",
      "Les choix non validés seront abandonnés. Les sources vérifiées et leurs résultats seront conservés.",
    ))
  )
    return;
  if (await stash()) await send("go", { step });
}
function showError(message) {
  $("errors").textContent = message;
  $("errors").hidden = !message;
}
async function confirmAction(title, message, facts = []) {
  $("confirm-title").textContent = title;
  const contents = $("confirm-message");
  contents.replaceChildren();
  if (facts.length) {
    const list = node("dl", null, { className: "confirm-facts" });
    for (const [label, value] of facts) {
      const row = node("div");
      add(row, node("dt", label), node("dd", String(value)));
      list.append(row);
    }
    contents.append(list);
  }
  contents.append(node("p", message));
  const d = $("confirm");
  d.returnValue = "";
  d.showModal();
  return new Promise((resolve) =>
    d.addEventListener("close", () => resolve(d.returnValue === "yes"), {
      once: true,
    }),
  );
}
function showConnection() {
  if (state?.busy) return;
  $("settings-menu").open = false;
  $("server").value = state?.connection?.server || "";
  $("user").value = state?.accountLogin || $("user").value;
  $("secret").value = "";
  $("token-mode").checked = true;
  $("password-mode").checked = false;
  const c = state?.connection;
  $("source-access-path").textContent = c
    ? `${c.server}/${c.owner}/${c.repository}`
    : "À choisir après connexion";
  const publication = state?.publicationAccess;
  $("publication-repository").value = publication
    ? `${publication.connection.server}/${publication.connection.owner}/${publication.connection.repository}`
    : `${c?.server || "http://10.0.0.7:3000"}/forgejo/StarSeagulls-Patch`;
  $("publication-user").value = publication?.login || state?.accountLogin || "";
  $("publication-token-mode").checked = true;
  $("publication-password-mode").checked = false;
  $("publication-secret").value = "";
  updateAccessMode(false);
  updateAccessMode(true);
  selectAccessTab(!state.home && state.draft.step > 1);
  $("connection").showModal();
}
function selectAccessTab(publication) {
  $("connection-form").hidden = publication;
  $("publication-form").hidden = !publication;
  $("read-tab").setAttribute("aria-selected", String(!publication));
  $("publish-tab").setAttribute("aria-selected", String(publication));
}
function updateAccessMode(publication) {
  const prefix = publication ? "publication-" : "";
  const token = $(prefix + "token-mode").checked;
  $(prefix + "user-field").hidden = token;
  $(prefix + "user").required = !token;
  $(prefix + "user").disabled = token;
  $(prefix + "secret-label").textContent = token
    ? publication
      ? "Jeton d’écriture — write:repository"
      : "Jeton de lecture — read:repository"
    : "Mot de passe — droits du compte";
  $(
    publication ? "publication-password-warning" : "source-password-warning",
  ).hidden = token;
  $(prefix + "secret").autocomplete = token ? "off" : "current-password";
}
$("read-tab").addEventListener("click", () => selectAccessTab(false));
$("publish-tab").addEventListener("click", () => selectAccessTab(true));
for (const id of ["read-tab", "publish-tab"])
  $(id).addEventListener("keydown", (e) => {
    if (e.key === "ArrowLeft" || e.key === "ArrowRight") {
      e.preventDefault();
      const publication = id === "read-tab";
      selectAccessTab(publication);
      $(publication ? "publish-tab" : "read-tab").focus();
    }
  });
for (const id of ["publication-token-mode", "publication-password-mode"])
  $(id).addEventListener("change", () => {
    $("publication-secret").value = "";
    updateAccessMode(true);
  });
$("publication-forget").addEventListener("click", () =>
  send("publication-forget"),
);
$("publication-form").addEventListener("submit", async (e) => {
  e.preventDefault();
  await send("publication-access", {
    repository: $("publication-repository").value,
    user: $("publication-token-mode").checked
      ? ""
      : $("publication-user").value,
    secret: $("publication-secret").value,
    token: $("publication-token-mode").checked,
    remember: $("publication-remember").checked,
  });
  $("publication-secret").value = "";
});
$("settings").addEventListener("click", showConnection);
$("close-connection").addEventListener("click", () => $("connection").close());
for (const id of ["token-mode", "password-mode"])
  $(id).addEventListener("change", () => {
    $("secret").value = "";
    updateAccessMode(false);
  });
$("connection-form").addEventListener("submit", async (e) => {
  e.preventDefault();
  const data = {
    server: $("server").value,
    user: $("token-mode").checked ? "" : $("user").value,
    secret: $("secret").value,
    token: $("token-mode").checked,
    remember: $("remember-access").checked,
  };
  if (await send("connect", data)) {
    const retry = pendingResume;
    pendingResume = null;
    $("connection").close();
    if (retry) await resumePreparation(retry.id, retry.edit);
  }
  $("secret").value = "";
});
$("connection").addEventListener("close", () => {
  pendingResume = null;
  $("secret").value = "";
  $("publication-secret").value = "";
});
$("show-log").addEventListener("click", () => {
  const visible = $("journal").hidden;
  $("journal").hidden = !visible;
  $("show-log").textContent = visible
    ? "Masquer les journaux"
    : "Afficher les journaux";
  $("show-log").setAttribute("aria-expanded", String(visible));
  if (visible && followLogs) $("log").scrollTop = $("log").scrollHeight;
});
$("quit").addEventListener("click", async () => {
  if (
    !(await confirmAction(
      "Quitter Publisher ?",
      "Les champs de cette page seront enregistrés, puis le programme local sera arrêté.",
    ))
  )
    return;
  try {
    if (!(await stash())) return;
    const result = await request("quit", {});
    stopped = true;
    $("main").replaceChildren(node("section", result.message));
    $("steps").hidden = true;
    $("back").disabled =
      $("next").disabled =
      $("quit").disabled =
      $("settings").disabled =
        true;
    $("activity").textContent = "Programme arrêté";
    $("connectivity").textContent = "Publisher arrêté";
    for (const id of [
      "save-draft",
      "drafts",
      "packages",
      "reading-scale",
      "source-settings",
    ])
      $(id).disabled = true;
  } catch (e) {
    showError(e.message);
  }
});
$("back").addEventListener("click", () =>
  go(Math.max(1, state.draft.step - 1)),
);
$("next").addEventListener("click", async () => {
  const d = state.draft;
  if (d.step === 1) {
    const data = {
      baselineRef: $("baseline-ref")?.value || "",
      releaseId: Number($("release-ref")?.value || 0),
      baselineLocal: $("baseline-local")?.value || "",
      candidateLocal: $("candidate-local")?.value || "",
      approveLocal: $("approve-local")?.checked || false,
      recaptureLocal:
        state.sourcesEditing &&
        (d.baselineMode === "local" || d.candidateMode === "local"),
    };
    if (
      d.candidateMode === "forgejo" &&
      Number(data.releaseId) !== d.releaseId &&
      notesDirty &&
      !(await confirmAction(
        "Changer de publication ?",
        "Vos notes personnalisées sont conservées. Vous pourrez reprendre les notes de la publication à l’étape Version et notes.",
      ))
    )
      return;
    if (
      !(await send("inspect", data)) &&
      ["authentication", "permission"].includes(state.errorKind)
    ) {
      showConnection();
      selectAccessTab(false);
    }
  }
  if (d.step === 2) await send("content");
  if (d.step === 3)
    await send("version", {
      version: $("version").value,
      notes: $("notes").value,
      output: $("output").value,
      previous: $("previous").value,
      first: $("first").checked,
      minLauncher: Number($("min-launcher").value),
    });
  if (d.step === 4 && state.package) await send("go", { step: 5 });
});
function render() {
  const d = state.resumption
    ? { ...state.draft, step: state.resumption.step }
    : state.draft;
  document.body.classList.toggle("is-home", state.home && !state.resumption);
  const sameStep = lastStep === d.step;
  const pageScroll = sameStep ? $("main").scrollTop : 0;
  const tableScroll = sameStep ? $("content-table")?.scrollTop || 0 : 0;
  lastStep = d.step;
  $("steps").replaceChildren();
  $("steps").hidden = state.home && !state.resumption;
  titles.forEach((title, i) => {
    if (i === 0) return;
    const b = button("", () => go(i));
    add(
      b,
      node("span", String(i) + ". "),
      node("span", title, { className: "step-title" }),
    );
    b.disabled = !!state.resumption || i > state.available;
    if (i === d.step) b.setAttribute("aria-current", "step");
    $("steps").append(b);
  });
  $("main").replaceChildren();
  const section = node("section", null, {
    className: d.step === 2 || d.step === 4 ? "wide" : "",
  });
  $("main").append(section);
  if (state.resumption) {
    const view = state.resumption,
      failed = view.status === "failed";
    section.append(node("h1", titles[view.step]));
    const c = card(
      section,
      failed ? "Reprise interrompue" : "Reprise en cours",
    );
    c.append(node("p", view.name + (view.version ? " · " + view.version : "")));
    c.append(
      node("p", view.reason, {
        role: failed ? "alert" : "status",
        className: failed ? "blocker" : "muted",
      }),
    );
    if (!failed)
      c.append(
        node(
          "p",
          "Cette étape sera disponible après le contrôle des sources et la restauration de ses résultats.",
          { className: "muted" },
        ),
      );
    else {
      const actions = node("div", null, { className: "toolbar" });
      actions.append(
        button(
          "Réessayer",
          async () => {
            if (["authentication", "permission"].includes(state.errorKind)) {
              pendingResume = { id: view.id, edit: view.edit };
              showConnection();
              selectAccessTab(false);
            } else await resumePreparation(view.id, view.edit);
          },
          "primary",
        ),
      );
      actions.append(
        button("Revenir aux sources", () => send("resume-sources")),
      );
      actions.append(
        button("Retour aux brouillons", () => send("resume-home")),
      );
      c.append(actions);
    }
    $("back").hidden = $("next").hidden = false;
    $("back").disabled = $("next").disabled = true;
    return;
  }
  if (state.home) {
    section.className = "welcome";
    add(
      section,
      node("h1", "Préparer une publication"),
      node(
        "p",
        "Comparez un original de référence et une version modifiée, puis conservez le patch complet destiné au launcher.",
        { className: "home-description" },
      ),
    );
    const c = card(section, "Votre espace de travail");
    const actions = node("div", null, { className: "actions" });
    actions.append(
      button(
        "Nouvelle publication",
        () => nameDraft(),
        state.hasDraft ? "" : "primary",
      ),
    );
    c.append(actions);
    actions.append(
      button("Publications Forgejo du Patch…", showPatchPublications),
    );
    const archivedCount = (state.savedPreparations || []).filter(
      (p) => p.archived,
    ).length;
    const archivedGroup = node("div", null, {
      id: "archived-drafts",
      hidden: !showArchivedDrafts,
    });
    archivedGroup.append(node("h3", `Brouillons archivés — ${archivedCount}`));
    if (archivedCount > 0) {
      const toggleArchives = button(
        `${showArchivedDrafts ? "Masquer" : "Afficher"} les brouillons archivés (${archivedCount})`,
        () => {
          showArchivedDrafts = !showArchivedDrafts;
          render();
        },
      );
      toggleArchives.setAttribute("aria-expanded", String(showArchivedDrafts));
      toggleArchives.setAttribute("aria-controls", "archived-drafts");
      c.append(toggleArchives);
    }
    for (const saved of state.savedPreparations || []) {
      if (saved.archived && !showArchivedDrafts) continue;
      const item = card(saved.archived ? archivedGroup : c, saved.name);
      item.append(
        node(
          "p",
          `${saved.version || "Version non définie"} · ${titles[Math.max(1, saved.step)]} · ${new Date(saved.savedAt).toLocaleString("fr-FR")}${saved.hasPackage ? " · export local conservé" : ""}`,
          { className: "muted" },
        ),
      );
      const tools = node("div", null, { className: "toolbar" });
      if (!saved.archived) {
        tools.append(
          button(
            saved.resumeKind === "recover"
              ? "Récupérer les choix"
              : "Reprendre le brouillon",
            () => resumePreparation(saved.id),
            "primary",
          ),
        );
        tools.querySelector("button").disabled = saved.resumeKind === "empty";
        item.append(node("p", saved.resumeReason, { className: "muted" }));
        tools.append(button("Renommer", () => nameDraft(saved.id)));
        tools.append(
          button("Archiver le brouillon", async () => {
            if (
              await confirmAction(
                "Archiver ce brouillon ?",
                "Le brouillon restera restaurable. Ses exports locaux seront conservés.",
              )
            )
              await send("archive-draft", { id: saved.id });
          }),
        );
      } else
        tools.append(
          button("Restaurer le brouillon", () =>
            send("restore-draft", { id: saved.id }),
          ),
        );
      item.append(tools);
    }
    if (archivedCount > 0) c.append(archivedGroup);
    add(
      section,
      node(
        "p",
        "Fermer cet onglet laisse Publisher disponible près de l’horloge Windows. Utilisez Quitter Publisher pour arrêter le programme.",
        { className: "muted" },
      ),
    );
    $("back").hidden = $("next").hidden = true;
    return;
  }
  $("back").hidden = $("next").hidden = false;
  $("back").disabled = d.step <= 1;
  $("next").disabled = d.step === 5 || (d.step === 4 && !state.package);
  section.append(node("h1", titles[d.step]));
  if (state.resumeNotice)
    section.append(
      node("p", state.resumeNotice, { className: "notice", role: "status" }),
    );
  if (d.step === 1) sources(section);
  if (d.step === 2) content(section);
  if (d.step === 3) version(section);
  if (d.step === 4) report(section);
  if (d.step === 5) packagePage(section);
  if (state.viewingRetained) {
    $("back").hidden = $("next").hidden = true;
    section.append(button("Retour à la préparation", () => send("return")));
    $("steps")
      .querySelectorAll("button")
      .forEach((b) => (b.disabled = true));
  }
  $("main").scrollTop = pageScroll;
  if ($("content-table")) $("content-table").scrollTop = tableScroll;
}
function origins(section, values = state.draft) {
  const grid = node("div", null, { className: "source-grid" });
  section.append(grid);
  for (const [key, title] of [
    ["baselineMode", "Original de référence"],
    ["candidateMode", "Version à distribuer"],
  ]) {
    const c = card(grid, title);
    const choices = node("div", null, { className: "choices" });
    for (const [value, text] of [
      ["forgejo", "Forgejo"],
      ["local", "Dossier local"],
    ]) {
      const label = node("label", null, { className: "choice" });
      add(
        label,
        node("input", null, {
          type: "radio",
          name: key,
          value,
          checked: values[key] === value,
        }),
        node("span", text),
      );
      choices.append(label);
    }
    c.append(choices);
  }
}
function sources(section) {
  const d = state.draft;
  const sourceSummary = node("div", null, { className: "toolbar" });
  add(
    sourceSummary,
    node(
      "span",
      `Original : ${d.baselineMode === "forgejo" ? "Forgejo" : "Dossier local"} · Version à distribuer : ${d.candidateMode === "forgejo" ? "Forgejo" : "Dossier local"}`,
    ),
    button("Origine des sources…", showSourceSettings),
  );
  section.append(sourceSummary);
  const forgejo = d.baselineMode === "forgejo" || d.candidateMode === "forgejo";
  if (forgejo) {
    const c = card(section, "Dépôt cible");
    const row = node("div", null, { className: "target-row" });
    add(
      row,
      button("Changer de cible", () =>
        state.connected ? send("repositories") : showConnection(),
      ),
      select(
        "repository",
        state.repositories.map((r) => ({
          value: r.fullName,
          label: r.fullName,
        })),
        state.connection
          ? state.connection.owner + "/" + state.connection.repository
          : "",
        (state.targetValidated && !state.targetEditing) || !state.connected,
      ),
    );
    const remember = check(
      row,
      "Mémoriser",
      "remember-repository",
      d.rememberRepository,
    );
    remember.disabled = state.targetValidated && !state.targetEditing;
    const validate = button("Valider", async () => {
      const changed =
        $("repository").value !==
        state.connection.owner + "/" + state.connection.repository;
      if (
        changed &&
        state.sourcesVerified &&
        !(await confirmAction(
          "Changer de dépôt cible ?",
          "La comparaison et les contrôles suivants seront à refaire. Les notes et les exports conservés restent disponibles.",
        ))
      )
        return;
      await send("target", {
        repository: $("repository").value,
        remember: remember.checked,
        confirmChange: true,
      });
    });
    validate.disabled =
      (state.targetValidated && !state.targetEditing) || !state.connected;
    row.append(validate);
    if (state.targetEditing)
      row.append(button("Annuler", () => send("cancel-target-edit")));
    c.append(row);
    const refresh = node("div", null, { className: "refresh-row" });
    const b = button("Actualiser", () => send("refresh"));
    b.disabled = !state.targetValidated;
    add(
      refresh,
      b,
      node(
        "time",
        state.refreshedAt
          ? "Dernière actualisation : " +
              new Date(state.refreshedAt).toLocaleString("fr-FR")
          : "Références non chargées",
      ),
    );
    section.append(refresh);
    if (!state.connected)
      section.append(
        button("Se connecter à Forgejo", showConnection, "primary"),
      );
  }
  if (state.sourcesVerified) {
    const edit = node("div", null, { className: "toolbar" });
    edit.append(
      button(
        state.sourcesEditing
          ? "Annuler la modification"
          : "Modifier les sources vérifiées…",
        async () => {
          if (state.sourcesEditing) return send("cancel-source-edit");
          if (
            await confirmAction(
              "Modifier les sources vérifiées ?",
              "Les résultats sont conservés pendant la sélection. Valider de nouvelles sources imposera de refaire la comparaison et les contrôles suivants. Les exports existants restent conservés.",
            )
          )
            await send("edit-sources", { confirmChange: true });
        },
      ),
    );
    section.append(edit);
    if (state.referencesChanged)
      section.append(
        node(
          "p",
          "Des références distantes ont changé. Les sources figées sont conservées ; modifiez-les explicitement pour adopter les nouvelles références.",
          { className: "notice" },
        ),
      );
  }
  const a = card(
    section,
    "Original de référence" +
      (d.baselineMode === "forgejo"
        ? " — " +
          state.baselines.length +
          " baseline" +
          (state.baselines.length === 1 ? " trouvée" : "s trouvées")
        : ""),
  );
  if (d.baselineMode === "forgejo") {
    a.append(
      select(
        "baseline-ref",
        state.baselines.map((b) => ({
          value: b.reference,
          label:
            b.reference.replace("refs/publisher/tags/", "") +
            " — " +
            b.commit.slice(0, 12),
        })),
        d.baselineRef,
        !state.targetValidated ||
          (state.sourcesVerified && !state.sourcesEditing),
      ),
    );
    if (state.targetValidated && !state.baselines.length)
      a.append(
        node("p", "Aucun tag baseline/ disponible dans ce dépôt.", {
          className: "muted",
        }),
      );
  } else field(a, "Dossier de l’original", "baseline-local", d.baselineLocal);
  const b = card(
    section,
    "Version à distribuer" +
      (d.candidateMode === "forgejo"
        ? " — " +
          state.releases.length +
          " publication" +
          (state.releases.length === 1 ? " trouvée" : "s trouvées")
        : ""),
  );
  if (d.candidateMode === "forgejo") {
    const s = select(
      "release-ref",
      state.releases.map((r) => ({
        value: r.id,
        label: r.tag + " — " + r.title,
      })),
      d.releaseId,
      !state.targetValidated ||
        (state.sourcesVerified && !state.sourcesEditing),
    );
    b.append(s);
    const preview = node("div", "", { className: "notes-preview" });
    b.append(preview);
    const update = () => {
      preview.textContent =
        state.releases.find((r) => r.id === Number(s.value))?.notes || "";
    };
    s.addEventListener("change", update);
    update();
    if (state.targetValidated && !state.releases.length)
      b.append(
        node("p", "Aucune publication disponible dans ce dépôt.", {
          className: "muted",
        }),
      );
  } else
    field(
      b,
      "Dossier de la version complète",
      "candidate-local",
      d.candidateLocal,
    );
  for (const id of ["baseline-local", "candidate-local"])
    if ($(id)) $(id).disabled = state.sourcesVerified && !state.sourcesEditing;
  if (
    (!state.sourcesVerified || state.sourcesEditing) &&
    (d.baselineMode === "local" || d.candidateMode === "local")
  )
    check(
      section,
      "Autoriser la capture privée des dossiers locaux, sans modifier leurs fichiers",
      "approve-local",
    );
}
async function changeDecision(paths, usage) {
  const changes = state.draft.rules.some(
    (r) => paths.includes(r.path) && r.usage !== usage,
  );
  if (
    changes &&
    (state.report || state.package) &&
    !(await confirmAction(
      "Modifier le contenu du patch ?",
      "Le rapport et la préparation seront à refaire. Les sources, les notes et les exports déjà conservés seront préservés.",
    ))
  ) {
    render();
    return;
  }
  return send("decision", { paths, usage, confirmChange: true });
}
function content(section) {
  const toolbar = node("div", null, { className: "toolbar" });
  const search = node("input", null, {
    placeholder: "Filtrer par chemin…",
    value: pathFilter,
    ariaLabel: "Filtrer par chemin",
  });
  const filter = select(
    "decision-filter",
    [
      { value: "working", label: "À examiner et inclus" },
      { value: "all", label: "Tous les fichiers" },
      { value: "review", label: "À examiner" },
      { value: "shared", label: "Inclus" },
      { value: "exclude", label: "Exclus" },
    ],
    decisionFilter,
  );
  filter.firstChild.remove();
  const clear = button("Effacer les filtres", () => {
    pathFilter = "";
    decisionFilter = "working";
    contentRefresh();
  });
  add(toolbar, search, filter, clear);
  section.append(toolbar);
  search.addEventListener("input", () => {
    pathFilter = search.value;
    drawRows();
  });
  filter.addEventListener("change", () => {
    decisionFilter = filter.value;
    drawRows();
  });
  const actions = node("div", null, { className: "toolbar" });
  for (const usage of ["shared", "exclude", "review"]) {
    const b = button(
      usage === "shared"
        ? "Inclure"
        : usage === "exclude"
          ? "Exclure"
          : "Remettre à examiner",
      () => changeDecision([...selected], usage),
    );
    b.dataset.bulk = "true";
    actions.append(b);
  }
  actions.append(node("span", "", { id: "content-stats", className: "stats" }));
  section.append(actions);
  const wrap = node("div", null, {
    className: "table-wrap",
    id: "content-table",
  });
  const table = node("table");
  const head = node("thead"),
    row = node("tr"),
    cell = node("th", null, { className: "check-col" });
  const all = node("input", null, {
    type: "checkbox",
    id: "select-all",
    ariaLabel: "Cocher tous les fichiers modifiables affichés",
  });
  cell.append(all);
  add(
    row,
    cell,
    node("th", "Fichier"),
    node("th", "Décision", { className: "decision-col" }),
    node("th", "Motif", { className: "reason-col" }),
  );
  head.append(row);
  add(table, head, node("tbody", null, { id: "content-rows" }));
  wrap.append(table);
  section.append(wrap);
  section.append(
    node("div", "Aucun fichier ne correspond aux filtres.", {
      id: "empty-content",
      className: "empty",
      hidden: true,
    }),
  );
  all.addEventListener("change", () => {
    for (const r of visibleRules())
      if (!protectedRule(r)) {
        if (all.checked) selected.add(r.path);
        else selected.delete(r.path);
      }
    drawRows();
  });
  drawRows();
}
function contentRefresh() {
  const y = $("content-table")?.scrollTop || 0;
  const section = $("main").firstChild;
  section.replaceChildren(node("h1", titles[2]));
  content(section);
  $("content-table").scrollTop = y;
}
function protectedRule(r) {
  return state.protectedPaths.includes(r.path);
}
function visibleRules() {
  return state.draft.rules.filter(
    (r) =>
      r.path.toLowerCase().includes(pathFilter.toLowerCase()) &&
      (decisionFilter === "all" ||
        (decisionFilter === "working" &&
          ["review", "shared"].includes(r.usage)) ||
        r.usage === decisionFilter),
  );
}
function drawRows() {
  const wrap = $("content-table"),
    offset = wrap.scrollTop;
  const rules = visibleRules();
  const editable = rules.filter((r) => !protectedRule(r));
  const allowed = new Set(editable.map((r) => r.path));
  selected = new Set([...selected].filter((p) => allowed.has(p)));
  const body = $("content-rows");
  body.replaceChildren();
  for (const r of rules) {
    const protectedFile = protectedRule(r);
    const row = node("tr", null, {
      className: protectedFile ? "protected" : "",
    });
    const checkCell = node("td", null, { className: "check-col" });
    if (!protectedFile) {
      const box = node("input", null, {
        type: "checkbox",
        checked: selected.has(r.path),
        ariaLabel: "Sélectionner " + r.path,
      });
      box.addEventListener("change", () => {
        if (box.checked) selected.add(r.path);
        else selected.delete(r.path);
        updateSelection(editable);
      });
      checkCell.append(box);
    }
    const decision = select(
      "",
      Object.entries(decisions).map(([value, label]) => ({ value, label })),
      r.usage,
      protectedFile,
    );
    decision.firstChild.remove();
    decision.className = r.usage;
    decision.setAttribute("aria-label", "Décision pour " + r.path);
    decision.addEventListener("change", () =>
      changeDecision([r.path], decision.value),
    );
    const dc = node("td");
    dc.append(decision);
    add(
      row,
      checkCell,
      node("td", r.path, { title: r.path }),
      dc,
      node("td", r.reason),
    );
    body.append(row);
  }
  $("empty-content").hidden = rules.length > 0;
  updateSelection(editable);
  wrap.scrollTop = offset;
}
function updateSelection(editable) {
  const n = selected.size;
  const all = $("select-all");
  all.checked = editable.length > 0 && n === editable.length;
  all.indeterminate = n > 0 && n < editable.length;
  all.disabled = editable.length === 0;
  document
    .querySelectorAll("[data-bulk]")
    .forEach((b) => (b.disabled = n === 0));
  const protectedCount = state.draft.rules.filter(protectedRule).length;
  $("content-stats").textContent =
    n +
    " fichier" +
    (n > 1 ? "s" : "") +
    " coché" +
    (n > 1 ? "s" : "") +
    " · " +
    visibleRules().length +
    "/" +
    state.draft.rules.length +
    " affichés · " +
    protectedCount +
    " protégés";
}
function version(section) {
  versionAvailable = null;
  $("next").disabled = true;
  const d = state.draft;
  const c = card(section, "Identité du paquet");
  const versionField = field(c, "Version du patch", "version", d.version);
  const availability = node(
    "p",
    "Vérification de la disponibilité de cette version…",
    { role: "status", className: "muted" },
  );
  c.append(availability);
  const replaceExport = button(
    "Archiver l’export et refaire cette version",
    async () => {
      if (
        !(await confirmAction(
          "Refaire cet export local ?",
          "L’export existant sera conservé dans les archives. La même version pourra être préparée à nouveau localement. Les publications distantes restent inchangées.",
        ))
      )
        return;
      if (!(await stash())) return;
      if (
        await send("archive-export", {
          version: versionField.value,
          output: outputField.value,
        })
      )
        render();
    },
  );
  replaceExport.hidden = true;
  c.append(replaceExport);
  versionField.setAttribute("aria-describedby", "version-availability");
  availability.id = "version-availability";
  const notes = field(
    c,
    "Notes de cette version",
    "notes",
    d.notes,
    "textarea",
  );
  notes.addEventListener("input", () => (notesDirty = true));
  const release = state.releases.find((r) => r.id === d.releaseId);
  if (release)
    c.append(
      button("Reprendre les notes de la publication", async () => {
        if (
          await confirmAction(
            "Remplacer les notes ?",
            "Les notes du paquet seront remplacées par celles de " +
              release.tag +
              ".",
          )
        ) {
          notes.value = release.notes;
          notesDirty = false;
        }
      }),
    );
  const history = card(section, "Publication précédente");
  field(history, "Manifeste précédent (si disponible)", "previous", d.previous);
  check(
    history,
    "Je confirme qu’il s’agit du premier paquet pour cette référence",
    "first",
    d.first,
  );
  history.append(
    node(
      "p",
      state.publicationAccess &&
        d.baselineMode === "forgejo" &&
        d.candidateMode === "forgejo"
        ? "L’historique sera récupéré automatiquement dans le dépôt Patch lors de la vérification. Le premier paquet sera déterminé par cette lecture complète."
        : "Sans dépôt Patch configuré, choisissez un manifeste local précédent ou confirmez le premier paquet.",
      { className: "muted" },
    ),
  );
  if (
    state.publicationAccess &&
    d.baselineMode === "forgejo" &&
    d.candidateMode === "forgejo"
  ) {
    $("previous").closest(".field").hidden = true;
    $("first").closest("label").hidden = true;
  }
  const details = node("details");
  details.append(
    node("summary", "Dossier de sortie et compatibilité launcher"),
  );
  const outputField = field(
    details,
    "Dossier privé des paquets",
    "output",
    d.output,
  );
  field(
    details,
    "Build minimal du launcher",
    "min-launcher",
    d.minLauncher,
    "number",
  );
  section.append(details);
  let availabilityQuery = 0,
    availabilityTimer;
  async function checkAvailability() {
    const query = ++availabilityQuery;
    try {
      const result = await request("version-check", {
        version: versionField.value,
        output: outputField.value,
      });
      if (query !== availabilityQuery || !versionField.isConnected) return;
      availability.textContent = result.message;
      availability.className = result.available ? "muted" : "blocker";
      replaceExport.hidden = !result.occupied;
      versionAvailable = result.available;
      $("next").disabled = !versionAvailable;
    } catch (e) {
      if (query !== availabilityQuery || !versionField.isConnected) return;
      availability.textContent = "Disponibilité non vérifiée : " + e.message;
      availability.className = "blocker";
      replaceExport.hidden = true;
      versionAvailable = false;
      $("next").disabled = true;
    }
  }
  for (const input of [versionField, outputField])
    input.addEventListener("input", () => {
      availabilityQuery++;
      versionAvailable = null;
      $("next").disabled = true;
      clearTimeout(availabilityTimer);
      availability.textContent =
        "Vérification de la disponibilité de cette version…";
      availability.className = "muted";
      replaceExport.hidden = true;
      availabilityTimer = setTimeout(checkAvailability, 250);
    });
  if ((state.report || state.package) && !state.versionEditing) {
    const editingToolbar = node("div", null, { className: "toolbar" });
    section.prepend(editingToolbar);
    editingToolbar.append(
      button("Modifier la version ou les notes…", async () => {
        if (
          await confirmAction(
            "Modifier les paramètres du paquet ?",
            "Une modification imposera de refaire le rapport et la préparation. Les sources, les décisions et les exports conservés restent disponibles.",
          )
        )
          await send("edit-version", { confirmChange: true });
      }),
    );
    for (const input of section.querySelectorAll("input, textarea"))
      input.disabled = true;
    for (const b of c.querySelectorAll("button")) b.disabled = true;
  }
  checkAvailability();
}
function report(section) {
  const r = state.report;
  const c = card(
    section,
    r
      ? r.blockers.length
        ? "Vérification bloquée"
        : "Vérification réussie"
      : "À vérifier",
  );
  if (r) {
    const stats = node("div", null, { className: "report-summary" });
    for (const [value, label] of [
      [r.version, "Version"],
      [bytes(r.downloadBytes), "Contenu du patch"],
      [
        r.differences.filter((d) => d.status !== "excluded").length,
        "Fichiers concernés",
      ],
    ]) {
      const s = node("div", null, { className: "stat" });
      add(s, node("strong", String(value)), node("span", label));
      stats.append(s);
    }
    c.append(stats);
    r.blockers.forEach((b) =>
      c.append(node("div", b, { className: "blocker" })),
    );
  } else
    c.append(
      node(
        "p",
        "Lancez la vérification des sources figées, du contenu et de l’historique.",
      ),
    );
  const actions = node("div", null, { className: "toolbar" });
  if (!state.package)
    actions.append(button("Vérifier le paquet", () => send("analyze")));
  const prepare = button(
    "Préparer le paquet",
    async () => {
      if (
        await confirmAction(
          "Préparer " + state.draft.version + " ?",
          "Le contenu vérifié sera conservé localement. Aucune publication vers Forgejo ou le site ne sera effectuée.",
        )
      )
        await send("prepare");
    },
    "primary",
  );
  prepare.disabled = !!state.package || !r || r.blockers.length > 0;
  if (state.package)
    actions.append(
      button(
        "Voir le paquet préparé",
        () => send("go", { step: 5 }),
        "primary",
      ),
    );
  actions.append(prepare);
  section.append(actions);
  if (r) {
    const wrap = node("div", null, { className: "table-wrap" }),
      table = node("table"),
      head = node("tr");
    for (const text of ["Fichier", "Action", "Taille", "Motif"])
      head.append(node("th", text));
    const th = node("thead");
    th.append(head);
    table.append(th);
    const body = node("tbody");
    const labels = {
      add: "Ajouter",
      replace: "Remplacer",
      changed: "Modifier",
      retained: "Conserver",
      excluded: "Exclu",
      "restore-original": "Restaurer",
      "remove-owned-addition": "Retirer",
    };
    for (const f of r.differences) {
      const row = node("tr", null, {
        className: f.status === "excluded" ? "protected" : "",
      });
      add(
        row,
        node("td", f.path, { title: f.path }),
        node("td", labels[f.status] || f.status),
        node("td", bytes(f.size)),
        node("td", f.reason),
      );
      body.append(row);
    }
    table.append(body);
    wrap.append(table);
    section.append(wrap);
  }
}
let websiteSettingsPath = "";
function packagePage(section) {
  const p = state.package;
  if (!p) {
    card(section, "Aucun paquet associé à cette préparation");
    return;
  }
  const c = card(
    section,
    p.experimental
      ? "Essai privé — publication indisponible"
      : "Paquet prêt à publier",
  );
  const stats = node("div", null, { className: "report-summary" });
  for (const [value, label] of [
    [p.version, "Version"],
    [p.count, "Fichiers"],
    [bytes(p.size), "Contenu"],
  ]) {
    const x = node("div", null, { className: "stat" });
    add(x, node("strong", String(value)), node("span", label));
    stats.append(x);
  }
  c.append(stats);
  const status = state.publicationStatus;
  if (status?.forgejo) {
    const r = status.forgejo;
    c.append(
      node(
        "p",
        `Forgejo : publication ${r.channel} confirmée le ${new Date(r.at).toLocaleString("fr-FR")} dans ${r.repository}.`,
        { className: "connected" },
      ),
    );
  } else
    c.append(
      node("p", "Aucune publication Forgejo confirmée pour ce manifeste.", {
        className: "muted",
      }),
    );
  for (const r of status?.website || [])
    c.append(
      node(
        "p",
        `Launcher : annonce ${r.channel} confirmée le ${new Date(r.at).toLocaleString("fr-FR")}.`,
        { className: "connected" },
      ),
    );
  if (!status?.website?.length)
    c.append(
      node(
        "p",
        "Aucune distribution au launcher confirmée pour ce manifeste.",
        { className: "muted" },
      ),
    );
  const details = node("details");
  details.append(node("summary", "Emplacement et empreinte du manifeste"));
  add(details, node("p", p.directory), node("code", p.manifestSha256));
  c.append(details);
  if (p.experimental) {
    c.append(
      node(
        "p",
        "Cet essai reste privé. Préparez une publication distincte pour distribuer son contenu.",
      ),
    );
    return;
  }
  const f = card(section, "1. Publication dans Forgejo");
  const target = state.publicationAccess?.connection;
  f.append(
    node(
      "p",
      target
        ? `${target.server}/${target.owner}/${target.repository}`
        : "Choisissez le dépôt Patch avec son accès d’écriture.",
    ),
  );
  f.append(
    node(
      "p",
      "Un commit conserve le manifeste et les notes. Le tag identifie cette version et la publication contient le ZIP du patch. Cela ne met pas à jour le launcher.",
      { className: "muted" },
    ),
  );
  f.append(
    button("Configurer l’accès d’écriture…", () => {
      showConnection();
      selectAccessTab(true);
    }),
  );
  const channel = select(
    "forgejo-channel",
    [
      { value: "beta", label: "Bêta" },
      { value: "stable", label: "Stable" },
    ],
    status?.forgejo?.channel ||
      (/beta|alpha|rc|test/i.test(p.version) ? "beta" : "stable"),
  );
  add(
    f,
    node("label", "Canal Forgejo", { htmlFor: "forgejo-channel" }),
    channel,
  );
  f.append(
    button(
      "Contrôler la publication Forgejo",
      async () => {
        if (
          !(await send("publication-review", {
            kind: "forgejo",
            channel: channel.value,
          }))
        ) {
          if (
            [
              "publication-access-required",
              "authentication",
              "permission",
            ].includes(state.errorKind)
          ) {
            showConnection();
            selectAccessTab(true);
          }
          return;
        }
        await confirmPublication();
      },
      "primary",
    ),
  );
  const w = card(section, "2. Distribution au launcher");
  w.append(
    node(
      "p",
      "Les fichiers sont transférés vers le stockage du site, contrôlés par HTTPS, puis annoncés dans le canal signé. La promotion stable exige la recette de la bêta distribuée.",
      { className: "muted" },
    ),
  );
  const webChannel = select(
    "website-channel",
    [
      { value: "beta", label: "Publier en bêta" },
      { value: "stable", label: "Promouvoir en stable" },
    ],
    "beta",
  );
  add(
    w,
    node("label", "Canal du patch", { htmlFor: "website-channel" }),
    webChannel,
  );
  const profile = state.websiteProfile;
  w.append(
    node(
      "p",
      profile.name +
        " — " +
        profile.sshUser +
        "@" +
        profile.sshHost +
        ":" +
        profile.sshPort,
    ),
  );
  w.append(node("p", profile.publicOrigin, { className: "muted" }));
  w.append(node("p", state.websiteProbe, { className: "muted" }));
  w.append(button("Configurer la distribution Web…", showWebsiteProfile));
  const help = node("details");
  help.append(node("summary", "Prérequis de distribution"));
  help.append(
    node(
      "p",
      "Le profil référence le contrat adopté, les validations du paquet précis et les clés privées conservées hors Git. Le transfert au site utilise son accès SSH dédié ; Forgejo utilise uniquement l’API Web. Aucun secret n’est affiché dans le journal.",
    ),
  );
  w.append(help);
  w.append(
    button(
      "Contrôler la distribution",
      async () => {
        if (
          await send("publication-review", {
            kind: "website",
            channel: webChannel.value,
          })
        )
          await confirmPublication();
      },
      "primary",
    ),
  );
}
async function confirmPublication() {
  const r = state.publicationReview;
  if (!r) return;
  if (
    !(await confirmAction(
      "Confirmer l’envoi réel ?",
      r.kind === "forgejo"
        ? "Le commit, le tag et la publication Patch seront créés. Le launcher reste inchangé."
        : "Les fichiers seront transférés puis le canal du launcher sera mis à jour.",
      [
        ["Version", r.version],
        ["Canal", r.channel === "beta" ? "Bêta" : "Stable"],
        ["Destination", r.destination],
        ["Manifeste SHA-256", r.manifestSha256],
      ],
    ))
  )
    return;
  await send("publication-confirm", { reviewId: r.id, confirmed: true });
}
function paintActivity() {
  if (!state) return;
  document.documentElement.className = "reading-" + state.readingScale;
  $("reading-scale").value = String(state.readingScale);
  $("reading-scale").disabled = state.busy;
  $("main").inert = state.busy && !savingEdits && !state.resumption;
  for (const id of ["next", "back", "settings", "quit"])
    if (state.busy) $(id).disabled = true;
  const accessCount = state.verifiedAccessCount;
  $("connectivity").textContent = state.startupChecking
    ? "Vérification des accès mémorisés…"
    : accessCount === 2
      ? "Forgejo connecté — 2/2 accès validés"
      : accessCount === 1
        ? `Forgejo — 1/2 accès validé (${state.connected ? "lecture" : "dépôt Patch"})`
        : "Forgejo déconnecté — 0/2 accès validé";
  $("connectivity").className = state.startupChecking
    ? "partial"
    : accessCount === 2
      ? "connected"
      : accessCount === 1
        ? "partial"
        : "";
  $("connectivity").title =
    `Lecture des sources : ${state.sourceAccessStatus || (state.connected ? "validée" : "à vérifier")}. ` +
    `Accès au dépôt Patch : ${state.publicationAccessVerified ? "validé" : "à vérifier"}. ` +
    state.publicationAccessStatus;
  if (!state.connected) {
    // Drop old options immediately, including while a new sign-in is still in flight.
    for (const id of ["repository", "baseline-ref", "release-ref"]) {
      const list = $(id);
      if (list) {
        list.replaceChildren(
          node("option", "Connexion requise", { value: "" }),
        );
        list.disabled = true;
      }
    }
  }
  $("progress").hidden =
    savingEdits || !state.busy || state.percentage === null;
  $("cancel-operation").hidden = !state.busy || savingEdits;
  $("cancel-operation").disabled = !state.canCancel;
  $("cancel-access").hidden = !state.busy;
  $("cancel-access").disabled = !state.canCancel;
  if (state.busy && state.percentage !== null)
    $("progress").value = state.percentage;
  else $("progress").removeAttribute("value");
  $("percent").textContent =
    state.busy && state.percentage !== null ? state.percentage + " %" : "";
  $("activity").textContent = state.busy && !savingEdits ? state.activity : "";
  $("detail").textContent = state.busy ? state.detail : "";
  if (state.started) {
    const seconds = Math.floor(
      ((state.busy
        ? Date.now()
        : new Date(state.ended || state.started).getTime()) -
        new Date(state.started).getTime()) /
        1000,
    );
    $("elapsed").textContent = state.busy
      ? String(Math.floor(seconds / 60)).padStart(2, "0") +
        ":" +
        String(seconds % 60).padStart(2, "0")
      : "";
  }
  if (savingEdits) $("elapsed").textContent = "";
  updateJournal(state.logs);
  const categories = {
    network: "Réseau indisponible",
    timeout: "Délai dépassé",
    tls: "Certificat du serveur",
    authentication: "Identification refusée",
    permission: "Droits insuffisants",
    server: "Erreur du serveur",
    "not-found-or-hidden": "Cible introuvable ou masquée",
  };
  const message = state.error || state.referenceError;
  const kind = state.error ? state.errorKind : state.referenceErrorKind;
  showError(
    !state.resumption && message
      ? (categories[kind] ? categories[kind] + " — " : "") + message
      : "",
  );
  $("connection-error").textContent =
    state.errorAction === "connect" ? state.error : "";
  $("connection-error").hidden =
    !state.error || state.errorAction !== "connect";
  $("publication-access-status").textContent = state.publicationAccessStatus;
  $("drafts").textContent = "Mes brouillons";
  $("drafts").hidden = state.home;
  $("save-draft").hidden =
    state.home || state.viewingRetained || !!state.resumption;
  $("save-draft").disabled = state.busy || state.sourcesEditing;
  $("save-draft").title = state.sourcesEditing
    ? "Validez ou annulez les choix de sources avant de sauvegarder."
    : "Enregistrer le brouillon";
  $("save-state").textContent = state.resumption
    ? ""
    : state.home
      ? "Brouillons enregistrés sur ce poste"
      : `« ${state.activePreparationName} » · ${state.busy && savingEdits ? "Enregistrement…" : state.savedAt ? "Enregistré à " + new Date(state.savedAt).toLocaleTimeString("fr-FR") : "Enregistrement automatique"}`;
  const sourceLocked = !state.home && state.draft.step > 1 && !state.resumption;
  $("connection-form").inert = state.busy || sourceLocked;
  $("source-access-lock").hidden = !sourceLocked;
  $("publication-form").inert = state.busy;
}
function poll() {
  if (!pollTask) pollTask = refreshState().finally(() => (pollTask = null));
  return pollTask;
}
async function refreshState() {
  if (stopped) return;
  try {
    const next = await request("state");
    const key = JSON.stringify([
      next.home,
      next.resumption,
      next.websiteProfile,
      next.websiteProbe,
      next.draft,
      next.available,
      next.sourcesEditing,
      next.targetEditing,
      next.versionEditing,
      next.referencesChanged,
      next.connected,
      next.targetValidated,
      next.repositories,
      next.releases,
      next.baselines,
      next.report,
      next.package,
      next.publicationStatus,
      next.publicationReview,
      next.publicationAccess,
      next.refreshedAt,
      next.catalog,
      next.viewingRetained,
      next.home ? next.savedPreparations : null,
      next.activePreparationId,
      next.home ? next.saved : null,
    ]);
    state = next;
    if ((!state.busy || state.resumption) && key !== signature) {
      signature = key;
      if (!savingEdits) render();
    }
    paintActivity();
    $("connection-form").querySelector("button[type=submit]").disabled =
      state.busy;
    $("settings").disabled = state.busy;
    $("source-settings").disabled =
      state.busy || state.viewingRetained || !!state.resumption;
    $("website-profile").disabled = state.busy || !!state.resumption;
    $("website-profile-status").textContent = state.websiteProbe;
    $("website-profile-error").textContent = state.errorAction?.startsWith(
      "website-",
    )
      ? state.error
      : "";
    $("website-profile-error").hidden = !$("website-profile-error").textContent;
    $("website-profile-form").inert = state.busy;
    $("web-profile-cancel").hidden =
      !state.busy ||
      !state.canCancel ||
      !state.websiteProbe.includes("en cours");
    $("drafts").disabled = state.busy || !!state.resumption;
    $("packages").disabled =
      state.busy || state.viewingRetained || !!state.resumption;
    $("quit").disabled = state.busy;
    if (!state.busy && !state.home && !state.resumption) {
      $("back").disabled = state.draft.step <= 1;
      $("next").disabled =
        state.draft.step === 5 ||
        (state.draft.step === 4 && !state.package) ||
        (state.draft.step === 3 && versionAvailable !== true);
    }
  } catch (e) {
    showError(e.message + " Retrouvez le programme via son icône Windows.");
  }
}
async function tick() {
  await poll();
  if (!stopped) setTimeout(tick, state?.busy ? 350 : 1200);
}
tick();

const websiteFields = [
  ["sshKeyFile", "Clé SSH du serveur Web (chemin local)"],
  ["signingKeyFile", "Clé de signature (chemin local)"],
  ["contractFile", "Contrat adopté"],
  ["adoptionFile", "Document d’adoption et clé publique"],
  ["approvalFile", "Approbation du manifeste et du canal"],
  ["acceptanceFile", "Recette de la bêta (pour promotion stable)"],
  ["betaReceiptFile", "Reçu de distribution bêta (pour promotion stable)"],
];
function showWebsiteProfile() {
  if (state.busy || state.resumption) return;
  $("settings-menu").open = false;
  const root = $("website-profile-fields");
  root.replaceChildren();
  const p = state.websiteProfile;
  field(root, "Nom du profil", "web-profile-name", p.name);
  const target = card(root, "Destination Web — contrat actuel"),
    grid = node("div", null, { className: "profile-grid" });
  target.append(grid);
  for (const [key, label] of [
    ["sshHost", "Serveur SSH / IP"],
    ["sshPort", "Port SSH"],
    ["sshUser", "Compte SSH"],
    ["remoteRoot", "Dossier distant"],
    ["publicOrigin", "Adresse HTTPS publique"],
  ])
    field(grid, label, "web-" + key, String(p[key])).readOnly = true;
  target.append(
    node(
      "p",
      "Cette cible est celle du contrat pris en charge. La modifier nécessite une adaptation du contrat et du transport ; les jetons Forgejo ne donnent pas accès à ce serveur.",
      { className: "muted" },
    ),
  );
  const keys = card(root, "Accès et signature");
  for (const [key, label] of websiteFields.slice(0, 2))
    field(keys, label, "web-" + key, p.settings[key] || "");
  keys.append(
    node(
      "p",
      "Seuls les chemins sont mémorisés. Les clés restent dans leurs fichiers privés, hors Git et hors paquets. Le contrôle de connexion ne crée aucun fichier distant.",
      { className: "muted" },
    ),
  );
  const proofs = node("details");
  proofs.append(node("summary", "Contrat et validations du paquet"));
  for (const [key, label] of websiteFields.slice(2))
    field(proofs, label, "web-" + key, p.settings[key] || "");
  proofs.append(
    node(
      "p",
      "L’approbation doit correspondre au manifeste et au canal exacts. Un profil mémorisé ou une connexion réussie ne valide pas une publication.",
      { className: "muted" },
    ),
  );
  root.append(proofs);
  const legacy = node("details");
  legacy.append(node("summary", "Importer une configuration existante"));
  field(legacy, "Fichier JSON privé", "web-legacy", "");
  legacy.append(
    button("Importer les références de fichiers", async () => {
      if (await send("website-import", { path: $("web-legacy").value }))
        showWebsiteProfile();
    }),
  );
  root.append(legacy);
  $("website-profile-status").textContent = state.websiteProbe;
  if (!$("website-profile-dialog").open)
    $("website-profile-dialog").showModal();
}
function websiteProfileInputs() {
  const data = { name: $("web-profile-name").value };
  for (const [key] of websiteFields) data[key] = $("web-" + key).value;
  return data;
}
$("website-profile").addEventListener("click", showWebsiteProfile);
$("website-profile-close").addEventListener("click", () =>
  $("website-profile-dialog").close(),
);
$("website-profile-form").addEventListener("submit", async (e) => {
  e.preventDefault();
  await send("website-profile", websiteProfileInputs());
});
$("website-profile-probe").addEventListener("click", async () => {
  if (await send("website-profile", websiteProfileInputs()))
    await send("website-probe");
});

$("web-profile-cancel").addEventListener("click", async () => {
  await request("cancel", {});
  await poll();
});
