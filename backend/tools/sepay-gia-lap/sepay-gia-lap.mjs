// SePay giả lập, chỉ chạy trên máy đang phát triển: một "ngân hàng" để thử luồng chuyển khoản khi chưa có SePay thật.
// - Trang http://localhost:5301: bấm để tạo giao dịch, gửi webhook thật hoặc giả, làm SePay "sập".
// - http://localhost:5301/v2/transactions: cùng dạng với API v2 của SePay, để Worker lấy giao dịch.
// Chạy: node sepay-gia-lap.mjs   (không cần cài thêm gì)
import { createServer } from "node:http";
import { createHmac, randomBytes, randomInt, randomUUID } from "node:crypto";
import { existsSync, readFileSync, writeFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";

const port = Number(process.env.PORT ?? 5301);
const api = process.env.API ?? "http://127.0.0.1:5217";
const stateFile = process.env.STATE ?? join(dirname(fileURLToPath(import.meta.url)), ".du-lieu.json");

const fresh = () => ({
  token: `gia-lap-token-${randomBytes(12).toString("hex")}`,
  secret: `gia-lap-secret-${randomBytes(12).toString("hex")}`,
  account: "0000000002",
  webhookPath: "",
  down: false,
  nextWebhookId: 700001,
  transactions: [], // cũ trước, mới sau
  log: [],
});
const state = existsSync(stateFile) ? { ...fresh(), ...JSON.parse(readFileSync(stateFile, "utf8")) } : fresh();
const save = () => writeFileSync(stateFile, JSON.stringify(state, null, 1));
save();

const vietnamNow = () => new Date(Date.now() + 7 * 3_600_000).toISOString().slice(0, 19).replace("T", " ");
function log(text) {
  state.log = [`${vietnamNow().slice(11)}  ${text}`, ...state.log].slice(0, 60);
  save();
}

// ---- API mà Worker gọi ----
function listTransactions(url, headers) {
  if (state.down) return [503, { message: "SePay giả lập đang sập" }];
  const page = Math.max(1, Number(url.searchParams.get("page") ?? 1));
  const perPage = Math.min(100, Math.max(1, Number(url.searchParams.get("per_page") ?? 20)));
  // Token khác (ví dụ kết nối thử của trung tâm khác) thấy danh sách rỗng, không thấy tiền của trung tâm đang thử.
  let rows = headers.authorization === `Bearer ${state.token}` ? [...state.transactions] : [];
  const since = url.searchParams.get("since_id");
  const from = url.searchParams.get("transaction_date_from");
  if (since) rows = rows.slice(rows.findIndex((x) => x.id === since) + 1);
  else if (from) rows = rows.filter((x) => x.transaction_date >= from);
  rows.reverse();
  const data = rows.slice((page - 1) * perPage, page * perPage).map(({ webhookId: _, ...x }) => x);
  return [200, { status: "success", data, meta: { pagination: { page, per_page: perPage, total: rows.length, has_more: page * perPage < rows.length } } }];
}

// ---- webhook ----
async function ring(body, { secret = state.secret, label }) {
  if (!state.webhookPath) throw new Error("Chưa dán địa chỉ webhook ở ô bên trên.");
  const raw = typeof body === "string" ? body : JSON.stringify(body);
  const timestamp = String(Math.floor(Date.now() / 1000));
  const signature = "sha256=" + createHmac("sha256", secret).update(`${timestamp}.${raw}`).digest("hex");
  try {
    const response = await fetch(api + state.webhookPath, {
      method: "POST", body: raw, signal: AbortSignal.timeout(30_000),
      headers: { "Content-Type": "application/json", "X-SePay-Signature": signature, "X-SePay-Timestamp": timestamp },
    });
    if (label) log(`${label}: API trả ${response.status}`);
    return response.status;
  } catch {
    if (label) log(`${label}: không gọi được API (${api}). API đã chạy chưa?`);
    return 0;
  }
}

const webhookOf = (x) => ({
  id: x.webhookId, gateway: x.bank_brand_name, transactionDate: x.transaction_date, accountNumber: x.account_number,
  subAccount: null, code: null, content: x.transaction_content, transferType: "in", description: x.transaction_content,
  transferAmount: x.amount_in, referenceCode: x.reference_number, accumulated: 0,
});

async function burst(count, label, send) {
  const counts = {};
  for (let i = 0; i < count; i++) {
    const status = await send(i);
    counts[status] = (counts[status] ?? 0) + 1;
  }
  log(`${label}: ${Object.entries(counts).map(([status, n]) => `${n} lần API trả ${status}`).join(", ")}`);
}

const money = (value) => `${Number(value).toLocaleString("vi-VN")}đ`;
const find = (id) => state.transactions.find((x) => x.id === id) ?? (() => { throw new Error("Không thấy giao dịch."); })();

const actions = {
  async setup({ webhook }) {
    const match = /\/api\/v1\/payments\/webhooks\/sepay\/[A-Za-z0-9_-]+/.exec(webhook ?? "");
    if (!match) throw new Error("Địa chỉ webhook phải có dạng …/api/v1/payments/webhooks/sepay/…");
    state.webhookPath = match[0];
    log("Đã lưu địa chỉ webhook");
  },
  async pay({ amount, content, webhook }) {
    const value = Number(String(amount ?? "").replace(/[.\s]/g, ""));
    if (!Number.isInteger(value) || value <= 0 || value > 2_000_000_000) throw new Error("Số tiền phải là số nguyên lớn hơn 0.");
    if (webhook && !state.webhookPath) throw new Error("Chưa dán địa chỉ webhook ở ô bên trên.");
    const row = {
      id: randomUUID(), bank_brand_name: "Vietcombank", account_number: state.account, transaction_date: vietnamNow(),
      amount_out: 0, amount_in: value, accumulated: 0, transaction_content: String(content ?? "").trim().slice(0, 300),
      reference_number: `GL${Date.now().toString(36).toUpperCase()}${randomInt(100, 999)}`, code: null, bank_account_id: "1",
      va: null, va_id: null, transfer_type: "in", webhook_success: webhook ? 1 : 0, webhookId: state.nextWebhookId++,
    };
    state.transactions.push(row);
    save();
    if (webhook) await ring(webhookOf(row), { label: `Chuyển ${money(value)}, webhook` });
    else log(`Chuyển ${money(value)}, KHÔNG gửi webhook`);
  },
  async resend({ id }) { await ring(webhookOf(find(id)), { label: "Gửi lại webhook cũ" }); },
  async edit({ id }) {
    const row = find(id);
    row.transaction_content += " (da sua)";
    log("Đã đổi nội dung một giao dịch cũ trong sổ SePay");
  },
  async twin({ id }) {
    const row = { ...find(id), id: randomUUID(), webhookId: state.nextWebhookId++ };
    state.transactions.push(row);
    save();
    await ring(webhookOf(row), { label: "Gửi bản trùng mã ngân hàng" });
  },
  async down() { state.down = !state.down; log(state.down ? "SePay: SẬP" : "SePay: hoạt động lại"); },
  async forged() {
    await burst(6, "6 webhook sai chữ ký",
      (i) => ring({ id: 1 + i, transferType: "in", transferAmount: 9_000_000, referenceCode: `GIA${i}` }, { secret: "khoa-sai" }));
  },
  async leaked() {
    const tag = Date.now().toString(36).toUpperCase();
    await burst(12, "12 webhook ký đúng nhưng không có tiền",
      (i) => ring({ id: state.nextWebhookId++, transferType: "in", transferAmount: 1_000_000 + i, referenceCode: `LO${tag}${i}`, content: "TIEN GIA" }, {}));
  },
  async broken() {
    await ring("khong phai json", { label: "Webhook không đọc được" });
    await ring(`{"id":${state.nextWebhookId++},"transferType":"out","content":"\\u0000"}`, { label: "Webhook có ký tự hỏng" });
  },
  async reset() {
    const { token, secret, webhookPath } = state;
    Object.assign(state, fresh(), { token, secret, webhookPath });
    log("Đã xoá mọi giao dịch giả");
  },
};

// ---- trang bấm ----
const page = `<!doctype html><html lang="vi"><meta charset="utf-8"><meta name="viewport" content="width=device-width">
<title>SePay giả lập</title><style>
body{font:16px/1.5 system-ui;max-width:1000px;margin:24px auto;padding:0 16px;color:#1c2430;background:#f6f7f9}
h1{font-size:24px;margin:0 0 4px}h2{font-size:18px;margin:0 0 12px}section{background:#fff;border:1px solid #dde1e7;border-radius:8px;padding:16px;margin:16px 0}
label{display:block;margin:8px 0}input[type=text]{width:100%;box-sizing:border-box;padding:8px;font:inherit;border:1px solid #b9c0ca;border-radius:6px}
button{font:inherit;padding:6px 12px;border:1px solid #b9c0ca;border-radius:6px;background:#fff;cursor:pointer;margin:2px 4px 2px 0}button.main{background:#12558f;color:#fff;border-color:#12558f}
button:disabled{opacity:.5}code{background:#eef1f5;padding:2px 6px;border-radius:4px;word-break:break-all}table{width:100%;border-collapse:collapse}td,th{text-align:left;padding:8px;border-top:1px solid #e6e9ee;vertical-align:top}
.scroll{overflow-x:auto}#error{color:#a11;min-height:24px}#down{color:#a11;font-weight:600}pre{white-space:pre-wrap;margin:0;font:14px/1.6 ui-monospace,monospace}.note{color:#566;margin:0 0 8px}
</style><h1>SePay giả lập</h1><p class="note">Tiền giả, chỉ chạy trên máy này. <span id="down"></span></p><p id="error" role="alert"></p>
<section><h2>1. Kết nối</h2><p>API token: <code id="token"></code></p><p>Secret Key webhook: <code id="secret"></code></p>
<label>Địa chỉ webhook (chép từ Học phí → Thanh toán tự động)<input type="text" id="webhook"></label><button class="main" onclick="act('setup',{webhook:webhook.value})">Lưu địa chỉ</button></section>
<section><h2>2. Chuyển khoản</h2><label>Số tiền<input type="text" id="amount" inputmode="numeric"></label><label>Nội dung (chép đúng từ mã QR)<input type="text" id="content"></label>
<label><input type="checkbox" id="ring" checked> Gửi webhook (bỏ tick để giả webhook bị mất)</label><button class="main" onclick="pay()">Chuyển tiền</button></section>
<section><h2>3. Sự cố và kẻ xấu</h2><button onclick="act('down')">Bật/tắt SePay sập</button><button onclick="act('forged')">Gửi 6 webhook sai chữ ký</button>
<button onclick="act('leaked')">Gửi 12 webhook giả ký đúng (lộ khoá)</button><button onclick="act('broken')">Gửi webhook hỏng</button></section>
<section><h2>4. Giao dịch</h2><div class="scroll"><table><thead><tr><th>Lúc</th><th>Số tiền</th><th>Nội dung</th><th></th></tr></thead><tbody id="rows"></tbody></table></div></section>
<section><h2>Nhật ký</h2><pre id="log"></pre></section><p><button onclick="confirm('Xoá mọi giao dịch giả?')&&act('reset')">Xoá mọi giao dịch giả</button></p>
<script>
const $=(id)=>document.getElementById(id);let filled=false;
async function show(){const s=await (await fetch('/state')).json();$('token').textContent=s.token;$('secret').textContent=s.secret;if(!filled){$('webhook').value=s.webhookPath;filled=true}
$('down').textContent=s.down?'SePay đang SẬP.':'';$('log').textContent=s.log.join('\\n');$('rows').replaceChildren(...s.transactions.reverse().map((x)=>{const tr=document.createElement('tr');
for(const t of [x.transaction_date,x.amount_in.toLocaleString('vi-VN')+'đ',x.transaction_content||'(trống)']){const td=document.createElement('td');td.textContent=t;tr.append(td)}
const td=document.createElement('td');for(const [a,t] of [['resend','Gửi lại webhook'],['edit','Sửa trong sổ SePay'],['twin','Tạo bản trùng']]){const b=document.createElement('button');b.textContent=t;b.onclick=()=>act(a,{id:x.id});td.append(b)}tr.append(td);return tr}))}
async function act(name,data={}){$('error').textContent='';document.querySelectorAll('button').forEach((b)=>b.disabled=true);
try{const r=await fetch('/do/'+name,{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify(data)});if(!r.ok)$('error').textContent=(await r.json()).message;await show();return r.ok}
finally{document.querySelectorAll('button').forEach((b)=>b.disabled=false)}}
async function pay(){if(await act('pay',{amount:$('amount').value,content:$('content').value,webhook:$('ring').checked})){$('amount').value='';$('content').value='';$('ring').checked=true}}
show()</script></html>`;

createServer(async (request, response) => {
  const url = new URL(request.url, `http://localhost:${port}`);
  const send = (status, body, type = "application/json; charset=utf-8") => {
    response.writeHead(status, { "Content-Type": type, "Cache-Control": "no-store" });
    response.end(typeof body === "string" ? body : JSON.stringify(body));
  };
  try {
    // Trang web khác mở trong cùng trình duyệt không được bấm hộ.
    if (!/^(localhost|127\.0\.0\.1)(:\d+)?$/.test(request.headers.host ?? "")) return send(403, { message: "Chỉ dùng trên máy này." });
    if (request.method === "GET" && url.pathname === "/v2/transactions") return send(...listTransactions(url, request.headers));
    if (request.method === "GET" && url.pathname === "/") return send(200, page, "text/html; charset=utf-8");
    if (request.method === "GET" && url.pathname === "/state") return send(200, state);
    const action = request.method === "POST" && url.pathname.startsWith("/do/") && url.pathname.slice(4);
    if (!action || !Object.hasOwn(actions, action)) return send(404, { message: "Không có." });
    if (request.headers["content-type"] !== "application/json") return send(415, { message: "Chỉ nhận JSON." });
    let raw = "";
    for await (const chunk of request) raw += chunk;
    await actions[action](JSON.parse(raw || "{}"));
    send(200, { ok: true });
  } catch (error) {
    send(400, { message: error.message });
  }
}).listen(port, "127.0.0.1", () => console.log(`SePay giả lập: http://localhost:${port}  (gửi webhook tới ${api})`));
