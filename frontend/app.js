// Configure this URL to your deployed Render / Railway API before deploying to Netlify,
// or override it at runtime via the top bar or ?api=https://your-api.onrender.com
const DEFAULT_API_BASE_URL = "http://localhost:5258";
const STORAGE_KEY = "inframonitor.apiBaseUrl";

const elements = {
  apiConfigForm: document.getElementById("api-config-form"),
  apiUrlInput: document.getElementById("api-url-input"),
  swaggerLink: document.getElementById("swagger-link"),
  autoRefreshToggle: document.getElementById("auto-refresh-toggle"),
  pingAllBtn: document.getElementById("ping-all-btn"),
  refreshBtn: document.getElementById("refresh-btn"),
  alertBanner: document.getElementById("alert-banner"),
  addTargetForm: document.getElementById("add-target-form"),
  addTargetBtn: document.getElementById("add-target-btn"),
  targetNameInput: document.getElementById("target-name"),
  targetUrlInput: document.getElementById("target-url"),
  targetsTbody: document.getElementById("targets-tbody"),
  lastSyncLabel: document.getElementById("last-sync-label"),
  kpiTotal: document.getElementById("kpi-total"),
  kpiOperational: document.getElementById("kpi-operational"),
  kpiUptime: document.getElementById("kpi-uptime"),
  kpiUptimeMeta: document.getElementById("kpi-uptime-meta"),
  kpiLatency: document.getElementById("kpi-latency"),
  kpiLatencyMeta: document.getElementById("kpi-latency-meta"),
  kpiSsl: document.getElementById("kpi-ssl"),
  kpiSslMeta: document.getElementById("kpi-ssl-meta"),
  historyModal: document.getElementById("history-modal"),
  historyModalTitle: document.getElementById("history-modal-title"),
  historyModalUrl: document.getElementById("history-modal-url"),
  historyModalStats: document.getElementById("history-modal-stats"),
  latencyChart: document.getElementById("latency-chart"),
  chartRangeLabel: document.getElementById("chart-range-label"),
  historyTbody: document.getElementById("history-tbody"),
  closeModalBtn: document.getElementById("close-modal-btn")
};

let apiBaseUrl = resolveInitialApiBaseUrl();
let autoRefreshTimer = null;

function resolveInitialApiBaseUrl() {
  const params = new URLSearchParams(window.location.search);
  const queryApi = params.get("api");
  if (queryApi) {
    const cleaned = normalizeBaseUrl(queryApi);
    localStorage.setItem(STORAGE_KEY, cleaned);
    return cleaned;
  }

  return normalizeBaseUrl(localStorage.getItem(STORAGE_KEY) || DEFAULT_API_BASE_URL);
}

function normalizeBaseUrl(url) {
  return url.trim().replace(/\/+$/, "");
}

function updateApiConfigUi() {
  elements.apiUrlInput.value = apiBaseUrl;
  elements.swaggerLink.href = `${apiBaseUrl}/swagger`;
}

function showBanner(message, type = "error") {
  elements.alertBanner.textContent = message;
  elements.alertBanner.classList.remove("hidden", "info");
  if (type === "info") {
    elements.alertBanner.classList.add("info");
  }
}

function hideBanner() {
  elements.alertBanner.classList.add("hidden");
}

async function apiRequest(path, options = {}) {
  const response = await fetch(`${apiBaseUrl}${path}`, {
    headers: {
      "Accept": "application/json",
      ...(options.body ? { "Content-Type": "application/json" } : {})
    },
    ...options
  });

  if (response.status === 204) {
    return null;
  }

  const contentType = response.headers.get("content-type") || "";
  const payload = contentType.includes("json")
    ? await response.json().catch(() => null)
    : await response.text().catch(() => "");

  if (!response.ok) {
    const detail =
      payload?.detail ||
      (payload?.errors ? Object.values(payload.errors).flat().join(" ") : null) ||
      payload?.title ||
      `Request failed with HTTP ${response.status}`;
    throw new Error(detail);
  }

  return payload;
}

async function loadTargets() {
  try {
    const targets = await apiRequest("/api/targets");
    hideBanner();
    renderKpis(targets);
    renderTargetsTable(targets);
    elements.lastSyncLabel.textContent = `Last synced at ${new Date().toLocaleTimeString()}`;
  } catch (error) {
    showBanner(`Unable to reach API at ${apiBaseUrl}: ${error.message}`);
    elements.targetsTbody.innerHTML = `
      <tr>
        <td colspan="8" class="empty-cell">
          Could not connect to <code>${escapeHtml(apiBaseUrl)}</code>. Verify the API is running and CORS is enabled.
        </td>
      </tr>`;
  }
}

function renderKpis(targets) {
  const total = targets.length;
  const operational = targets.filter(t => t.status === "Operational").length;
  const down = targets.filter(t => t.status === "Down").length;
  const warning = targets.filter(t => t.status === "Warning").length;

  elements.kpiTotal.textContent = String(total);
  elements.kpiOperational.textContent = total === 0
    ? "Add your first URL below"
    : `${operational} operational · ${warning} warning · ${down} down`;

  const uptimeValues = targets.map(t => t.uptimePercentage).filter(v => v !== null && v !== undefined);
  if (uptimeValues.length > 0) {
    const avgUptime = uptimeValues.reduce((a, b) => a + b, 0) / uptimeValues.length;
    elements.kpiUptime.textContent = `${avgUptime.toFixed(1)}%`;
    const totalChecks = targets.reduce((sum, t) => sum + (t.totalChecks || 0), 0);
    elements.kpiUptimeMeta.textContent = `${totalChecks.toLocaleString()} total probes recorded`;
  } else {
    elements.kpiUptime.textContent = "—";
    elements.kpiUptimeMeta.textContent = "No probes recorded yet";
  }

  const latencies = targets.map(t => t.lastLatencyMs).filter(v => v !== null && v !== undefined);
  if (latencies.length > 0) {
    const avgLat = Math.round(latencies.reduce((a, b) => a + b, 0) / latencies.length);
    const maxLat = Math.max(...latencies);
    elements.kpiLatency.textContent = `${avgLat} ms`;
    elements.kpiLatencyMeta.textContent = `Peak latest latency: ${maxLat} ms`;
  } else {
    elements.kpiLatency.textContent = "—";
    elements.kpiLatencyMeta.textContent = "Awaiting first probe";
  }

  const httpsTargets = targets.filter(t => t.sslExpiryDateUtc !== null && t.sslExpiryDateUtc !== undefined);
  const expiringSoon = httpsTargets.filter(t => t.sslDaysRemaining !== null && t.sslDaysRemaining <= 30);
  const invalidSsl = httpsTargets.filter(t => t.sslValid === false);

  elements.kpiSsl.textContent = httpsTargets.length > 0
    ? `${httpsTargets.length - invalidSsl.length}/${httpsTargets.length} Valid`
    : "—";
  elements.kpiSslMeta.textContent = expiringSoon.length > 0
    ? `${expiringSoon.length} expiring within 30 days`
    : "All certificates healthy";
}

function renderTargetsTable(targets) {
  if (targets.length === 0) {
    elements.targetsTbody.innerHTML = `
      <tr>
        <td colspan="8" class="empty-cell">
          No targets monitored yet. Add a URL above (e.g. <code>https://google.com</code>) to start tracking uptime and SSL certificates.
        </td>
      </tr>`;
    return;
  }

  elements.targetsTbody.innerHTML = targets.map(target => {
    const statusBadge = renderStatusBadge(target.status);
    const httpBadge = target.lastStatusCode
      ? `<span class="mono">${target.lastStatusCode}</span>`
      : target.lastError
        ? `<span class="badge badge-down" title="${escapeHtml(target.lastError)}">Error</span>`
        : `<span class="muted">—</span>`;

    const latencyCell = target.lastLatencyMs !== null && target.lastLatencyMs !== undefined
      ? `<span class="mono">${target.lastLatencyMs} ms</span>${
          target.averageLatencyMs != null
            ? `<span class="sub-metric">avg ${target.averageLatencyMs} ms</span>`
            : ""
        }`
      : `<span class="muted">—</span>`;

    const uptimeCell = target.uptimePercentage !== null && target.uptimePercentage !== undefined
      ? `<span class="mono">${target.uptimePercentage.toFixed(1)}%</span><span class="sub-metric">${target.totalChecks} checks</span>`
      : `<span class="muted">—</span>`;

    const sslCell = renderSslCell(target);
    const checkedCell = target.lastCheckedUtc
      ? `<span title="${escapeHtml(new Date(target.lastCheckedUtc).toISOString())}">${formatRelativeTime(target.lastCheckedUtc)}</span>`
      : `<span class="muted">Never</span>`;

    return `
      <tr>
        <td>${statusBadge}</td>
        <td>
          <span class="target-name">${escapeHtml(target.name)}</span>
          <a class="target-url" href="${escapeHtml(target.url)}" target="_blank" rel="noopener">${escapeHtml(target.url)}</a>
          ${target.lastError ? `<span class="sub-metric" style="color:#fca5a5">${escapeHtml(target.lastError)}</span>` : ""}
        </td>
        <td>${httpBadge}</td>
        <td>${latencyCell}</td>
        <td>${uptimeCell}</td>
        <td>${sslCell}</td>
        <td>${checkedCell}</td>
        <td class="align-right">
          <div class="row-actions">
            <button class="btn btn-ghost btn-sm" type="button" data-action="history" data-id="${target.id}">History</button>
            <button class="btn btn-ghost btn-sm" type="button" data-action="ping" data-id="${target.id}">Ping</button>
            <button class="btn btn-danger btn-sm" type="button" data-action="delete" data-id="${target.id}" data-name="${escapeHtml(target.name)}">Delete</button>
          </div>
        </td>
      </tr>`;
  }).join("");
}

function renderStatusBadge(status) {
  const map = {
    Operational: "badge-ok",
    Warning: "badge-warn",
    Down: "badge-down",
    Pending: "badge-pending"
  };
  const cls = map[status] || "badge-pending";
  return `<span class="badge ${cls}"><span class="badge-dot"></span>${escapeHtml(status)}</span>`;
}

function renderSslCell(target) {
  if (!target.sslExpiryDateUtc) {
    return `<span class="muted">N/A (HTTP)</span>`;
  }

  const expiryDate = new Date(target.sslExpiryDateUtc).toISOString().slice(0, 10);
  const days = target.sslDaysRemaining;

  let badgeClass = "badge-ok";
  if (target.sslValid === false || (days !== null && days <= 14)) {
    badgeClass = "badge-down";
  } else if (days !== null && days <= 30) {
    badgeClass = "badge-warn";
  }

  const label = target.sslValid === false
    ? "Invalid SSL"
    : days < 0
      ? `Expired (${Math.abs(days)}d ago)`
      : `${days}d left`;

  return `
    <span class="badge ${badgeClass}">${escapeHtml(label)}</span>
    <span class="sub-metric mono">${expiryDate}</span>`;
}

async function handleAddTarget(event) {
  event.preventDefault();
  const name = elements.targetNameInput.value.trim();
  const url = elements.targetUrlInput.value.trim();
  if (!name || !url) return;

  elements.addTargetBtn.disabled = true;
  elements.addTargetBtn.textContent = "Probing...";

  try {
    await apiRequest("/api/targets?checkNow=true", {
      method: "POST",
      body: JSON.stringify({ name, url })
    });
    elements.addTargetForm.reset();
    showBanner(`Added "${name}" and completed initial probe.`, "info");
    await loadTargets();
  } catch (error) {
    showBanner(`Could not add target: ${error.message}`);
  } finally {
    elements.addTargetBtn.disabled = false;
    elements.addTargetBtn.textContent = "Add & Probe";
  }
}

async function handlePingAll() {
  elements.pingAllBtn.disabled = true;
  elements.pingAllBtn.textContent = "Sweeping...";
  try {
    const result = await apiRequest("/api/targets/ping-all", { method: "POST" });
    showBanner(
      `Sweep completed: ${result.targetsChecked} checked (${result.healthyCount} healthy, ${result.unhealthyCount} unhealthy).`,
      "info"
    );
    await loadTargets();
  } catch (error) {
    showBanner(`Sweep failed: ${error.message}`);
  } finally {
    elements.pingAllBtn.disabled = false;
    elements.pingAllBtn.textContent = "Ping All Now";
  }
}

async function handleTableClick(event) {
  const button = event.target.closest("button[data-action]");
  if (!button) return;

  const { action, id, name } = button.dataset;

  if (action === "history") {
    await openHistoryModal(Number(id));
  } else if (action === "ping") {
    button.disabled = true;
    button.textContent = "...";
    try {
      await apiRequest(`/api/targets/${id}/ping`, { method: "POST" });
      await loadTargets();
    } catch (error) {
      showBanner(`Manual ping failed: ${error.message}`);
    } finally {
      button.disabled = false;
      button.textContent = "Ping";
    }
  } else if (action === "delete") {
    if (!confirm(`Remove "${name}" and all of its ping history?`)) return;
    button.disabled = true;
    try {
      await apiRequest(`/api/targets/${id}`, { method: "DELETE" });
      showBanner(`Removed "${name}".`, "info");
      await loadTargets();
    } catch (error) {
      showBanner(`Delete failed: ${error.message}`);
      button.disabled = false;
    }
  }
}

async function openHistoryModal(targetId) {
  elements.historyModal.classList.remove("hidden");
  elements.historyModalTitle.textContent = "Loading history...";
  elements.historyModalUrl.textContent = "";
  elements.historyModalStats.innerHTML = "";
  elements.latencyChart.innerHTML = "";
  elements.historyTbody.innerHTML = `<tr><td colspan="6" class="empty-cell">Loading...</td></tr>`;

  try {
    const data = await apiRequest(`/api/targets/${targetId}/history?limit=40`);
    elements.historyModalTitle.textContent = data.name;
    elements.historyModalUrl.textContent = data.url;

    const latest = data.history[0];
    elements.historyModalStats.innerHTML = `
      <div class="stat-pill"><span class="muted">Uptime</span><strong>${data.uptimePercentage != null ? `${data.uptimePercentage}%` : "—"}</strong></div>
      <div class="stat-pill"><span class="muted">Avg Latency</span><strong>${data.averageLatencyMs != null ? `${data.averageLatencyMs} ms` : "—"}</strong></div>
      <div class="stat-pill"><span class="muted">Samples Shown</span><strong>${data.history.length}</strong></div>
      ${latest?.sslIssuer ? `<div class="stat-pill"><span class="muted">SSL Issuer</span><strong style="font-size:0.78rem">${escapeHtml(extractCommonName(latest.sslIssuer))}</strong></div>` : ""}
    `;

    renderLatencyChart(data.history);
    renderHistoryRows(data.history);
  } catch (error) {
    elements.historyTbody.innerHTML = `<tr><td colspan="6" class="empty-cell">Failed to load history: ${escapeHtml(error.message)}</td></tr>`;
  }
}

function renderLatencyChart(history) {
  if (!history || history.length === 0) {
    elements.chartRangeLabel.textContent = "No samples";
    elements.latencyChart.innerHTML = `<p class="muted" style="margin:24px 0;text-align:center;">No latency samples recorded yet.</p>`;
    return;
  }

  const ordered = [...history].reverse(); // oldest -> newest
  const values = ordered.map(h => h.latencyMs);
  const maxVal = Math.max(...values, 10);
  const minVal = Math.min(...values);
  elements.chartRangeLabel.textContent = `Min ${minVal} ms · Max ${maxVal} ms`;

  const width = 820;
  const height = 140;
  const padX = 16;
  const padY = 16;
  const plotW = width - padX * 2;
  const plotH = height - padY * 2;

  const coords = ordered.map((item, idx) => {
    const x = ordered.length === 1
      ? width / 2
      : padX + (idx / (ordered.length - 1)) * plotW;
    const y = padY + plotH - (item.latencyMs / maxVal) * plotH;
    return { x, y, item };
  });

  const polylinePoints = coords.map(c => `${c.x.toFixed(1)},${c.y.toFixed(1)}`).join(" ");
  const areaPoints = `${coords[0].x.toFixed(1)},${(padY + plotH).toFixed(1)} ${polylinePoints} ${coords[coords.length - 1].x.toFixed(1)},${(padY + plotH).toFixed(1)}`;

  const circles = coords.map(c => {
    const color = c.item.isHealthy ? "#10b981" : "#ef4444";
    const title = `${new Date(c.item.timestampUtc).toISOString()} — ${c.item.latencyMs} ms (${c.item.statusCode ?? "ERR"})`;
    return `<circle cx="${c.x.toFixed(1)}" cy="${c.y.toFixed(1)}" r="3.5" fill="${color}"><title>${escapeHtml(title)}</title></circle>`;
  }).join("");

  elements.latencyChart.innerHTML = `
    <svg viewBox="0 0 ${width} ${height}" preserveAspectRatio="none" role="img" aria-label="Latency trend chart">
      <defs>
        <linearGradient id="latGrad" x1="0" y1="0" x2="0" y2="1">
          <stop offset="0%" stop-color="#38bdf8" stop-opacity="0.35" />
          <stop offset="100%" stop-color="#38bdf8" stop-opacity="0.02" />
        </linearGradient>
      </defs>
      <polygon points="${areaPoints}" fill="url(#latGrad)" />
      <polyline fill="none" stroke="#38bdf8" stroke-width="2" points="${polylinePoints}" />
      ${circles}
    </svg>`;
}

function renderHistoryRows(history) {
  if (history.length === 0) {
    elements.historyTbody.innerHTML = `<tr><td colspan="6" class="empty-cell">No ping history yet.</td></tr>`;
    return;
  }

  elements.historyTbody.innerHTML = history.map(item => `
    <tr>
      <td class="mono">${new Date(item.timestampUtc).toISOString().replace("T", " ").slice(0, 19)}</td>
      <td>${item.isHealthy ? `<span class="badge badge-ok">Healthy</span>` : `<span class="badge badge-down">Failed</span>`}</td>
      <td class="mono">${item.statusCode ?? "—"}</td>
      <td class="mono">${item.latencyMs} ms</td>
      <td class="mono">${item.sslExpiryDateUtc ? `${new Date(item.sslExpiryDateUtc).toISOString().slice(0, 10)} (${item.sslDaysRemaining}d)` : "—"}</td>
      <td class="muted">${escapeHtml(item.errorMessage || "OK")}</td>
    </tr>`).join("");
}

function closeHistoryModal() {
  elements.historyModal.classList.add("hidden");
}

function configureAutoRefresh() {
  if (autoRefreshTimer) {
    clearInterval(autoRefreshTimer);
    autoRefreshTimer = null;
  }
  if (elements.autoRefreshToggle.checked) {
    autoRefreshTimer = setInterval(loadTargets, 30_000);
  }
}

function formatRelativeTime(isoString) {
  const diffSec = Math.max(0, Math.floor((Date.now() - new Date(isoString).getTime()) / 1000));
  if (diffSec < 10) return "Just now";
  if (diffSec < 60) return `${diffSec}s ago`;
  const diffMin = Math.floor(diffSec / 60);
  if (diffMin < 60) return `${diffMin}m ago`;
  const diffHr = Math.floor(diffMin / 60);
  if (diffHr < 24) return `${diffHr}h ago`;
  return `${Math.floor(diffHr / 24)}d ago`;
}

function extractCommonName(dn) {
  const match = dn.match(/CN=([^,]+)/i);
  return match ? match[1] : dn;
}

function escapeHtml(value) {
  return String(value ?? "")
    .replaceAll("&", "&amp;")
    .replaceAll("<", "&lt;")
    .replaceAll(">", "&gt;")
    .replaceAll('"', "&quot;")
    .replaceAll("'", "&#39;");
}

// Event listeners
elements.apiConfigForm.addEventListener("submit", (event) => {
  event.preventDefault();
  const next = normalizeBaseUrl(elements.apiUrlInput.value);
  if (!next) return;
  apiBaseUrl = next;
  localStorage.setItem(STORAGE_KEY, apiBaseUrl);
  updateApiConfigUi();
  loadTargets();
});

elements.addTargetForm.addEventListener("submit", handleAddTarget);
elements.pingAllBtn.addEventListener("click", handlePingAll);
elements.refreshBtn.addEventListener("click", loadTargets);
elements.autoRefreshToggle.addEventListener("change", configureAutoRefresh);
elements.targetsTbody.addEventListener("click", handleTableClick);
elements.closeModalBtn.addEventListener("click", closeHistoryModal);
elements.historyModal.addEventListener("click", (event) => {
  if (event.target === elements.historyModal) {
    closeHistoryModal();
  }
});
document.addEventListener("keydown", (event) => {
  if (event.key === "Escape" && !elements.historyModal.classList.contains("hidden")) {
    closeHistoryModal();
  }
});

// Boot
updateApiConfigUi();
configureAutoRefresh();
loadTargets();
