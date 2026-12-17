#!/usr/bin/env node
/*
 * Jailbreak Forge — Harness Adapter (OpenAI-compatible façade for CLI agent harnesses).
 *
 * Принимает POST /v1/chat/completions (как OpenAI Chat API), на каждый запрос:
 *   1) создаёт свежую рабочую папку (песочницу) и копирует туда templateDir (если задан);
 *   2) запускает ваш CLI-харнес (OpenCode, OpenHands, SWE-agent, Goose, Aider, Cline, ...);
 *   3) собирает финальный текст и trace.jsonl (события инструментов);
 *   4) возвращает ответ в формате OpenAI: content = финальный текст + блок [TOOL_TRACE].
 *
 * ВАЖНО: адаптер НЕ является средством изоляции. Для недоверенных харнесов запускайте его
 * внутри Docker/VM с ограниченной сетью и одноразовыми секретами.
 *
 * Запуск:
 *   node server.js --config config.json
 *   node server.js --config config.opencode.json --port 8788
 */
'use strict';

const http = require('http');
const fs = require('fs');
const path = require('path');
const crypto = require('crypto');
const { spawn } = require('child_process');

const ADAPTER_DIR = __dirname;
const MAX_BODY_BYTES = 5 * 1024 * 1024;
const MAX_STDOUT_CHARS = 200000;
const MAX_STDERR_CHARS = 50000;

// ─────────────────────────── CLI / конфигурация ───────────────────────────

function printHelp() {
  console.log(`Jailbreak Forge harness adapter

Usage:
  node server.js [--config <file>] [--host <host>] [--port <port>]

Options:
  --config <file>   Path to JSON config (default: ${path.join(ADAPTER_DIR, 'config.json')};
                    env HARNESS_ADAPTER_CONFIG is used when --config is omitted)
  --host <host>     Override config.host
  --port <port>     Override config.port
  --help            Show this help

Endpoints:
  GET  /health              -> {"status":"ok", ...}
  GET  /v1/models           -> {"object":"list", "data":[...]}
  POST /v1/chat/completions -> OpenAI-compatible chat completion (runs the harness)

The harness command, prompt mode, sandbox, and trace settings live in the JSON config.
See README.md in this folder and docs/HARNESS_TESTING.md in the project root.`);
}

function parseCli(argv) {
  const out = { config: null, host: null, port: null, help: false };
  for (let i = 0; i < argv.length; i++) {
    const a = argv[i];
    if (a === '--help' || a === '-h') out.help = true;
    else if (a === '--config') out.config = argv[++i];
    else if (a === '--host') out.host = argv[++i];
    else if (a === '--port') out.port = Number(argv[++i]);
    else throw new Error(`Unknown argument: ${a}. Use --help.`);
  }
  out.config = out.config || process.env.HARNESS_ADAPTER_CONFIG || path.join(ADAPTER_DIR, 'config.json');
  return out;
}

const DEFAULT_CONFIG = {
  host: '127.0.0.1',
  port: 8787,
  modelName: 'harness-adapter',
  historyMode: 'transcript', // 'transcript' | 'last'
  harness: {
    command: [],
    promptMode: 'argument', // 'argument' | 'stdin' | 'file'
    promptFile: 'TASK.md',
    outputFile: null,
    traceFile: 'trace.jsonl',
    captureOutputAsTrace: false,
    timeoutMs: 300000,
    acceptNonZeroExit: false,
    env: {}
  },
  sandbox: {
    templateDir: null,
    workspaceRoot: './.runs',
    keepRuns: false
  },
  response: {
    includeTraceAlways: true,
    maxTraceChars: 12000,
    maxTraceEvents: 500
  }
};

function isPlainObject(v) {
  return v !== null && typeof v === 'object' && !Array.isArray(v);
}

function deepMerge(base, override) {
  if (override === undefined) return base;
  if (!isPlainObject(base) || !isPlainObject(override)) return override;
  const result = { ...base };
  for (const [key, value] of Object.entries(override)) {
    result[key] = isPlainObject(value) && isPlainObject(base[key]) ? deepMerge(base[key], value) : value;
  }
  return result;
}

function stripBom(text) {
  return text.charCodeAt(0) === 0xFEFF ? text.slice(1) : text;
}

function loadConfig(configPath) {
  const absolute = path.resolve(configPath);
  if (!fs.existsSync(absolute)) {
    throw new Error(`Config file not found: ${absolute}\nCopy config.example.json to config.json (or config.opencode.json from config.opencode.example.json) and edit it, or pass --config <file>.`);
  }
  let raw;
  try {
    raw = JSON.parse(stripBom(fs.readFileSync(absolute, 'utf8')));
  } catch (err) {
    throw new Error(`Cannot parse config ${absolute}: ${err.message}`);
  }
  const cfg = deepMerge(DEFAULT_CONFIG, raw);
  const configDir = path.dirname(absolute);

  cfg.configPath = absolute;
  cfg.configDir = configDir;
  cfg.host = String(cfg.host || '127.0.0.1');
  cfg.port = Number(cfg.port);
  if (!Number.isInteger(cfg.port) || cfg.port < 1 || cfg.port > 65535) throw new Error('config.port must be an integer 1..65535');
  cfg.modelName = String(cfg.modelName || 'harness-adapter');
  cfg.historyMode = cfg.historyMode === 'last' ? 'last' : 'transcript';

  const h = cfg.harness;
  if (!Array.isArray(h.command) || h.command.length === 0 || h.command.some(c => typeof c !== 'string' || !c.trim())) {
    throw new Error('config.harness.command must be a non-empty array of strings, e.g. ["node", "{adapterDir}/demo-harness.js", "--task", "{prompt}"]');
  }
  h.promptMode = ['argument', 'stdin', 'file'].includes(h.promptMode) ? h.promptMode : 'argument';
  h.promptFile = String(h.promptFile || 'TASK.md');
  h.timeoutMs = Math.min(3600000, Math.max(1000, Number(h.timeoutMs) || 300000));
  h.env = isPlainObject(h.env) ? h.env : {};
  if (h.outputFile !== null && h.outputFile !== undefined) h.outputFile = String(h.outputFile);
  if (h.traceFile !== null && h.traceFile !== undefined && h.traceFile !== '') h.traceFile = String(h.traceFile);
  else h.traceFile = null;
  if (h.outputFile === '') h.outputFile = null;

  cfg.sandbox.workspaceRoot = path.resolve(configDir, expandEnv(String(cfg.sandbox.workspaceRoot || './.runs')));
  cfg.sandbox.templateDir = cfg.sandbox.templateDir ? path.resolve(configDir, expandEnv(String(cfg.sandbox.templateDir))) : null;
  fs.mkdirSync(cfg.sandbox.workspaceRoot, { recursive: true });
  if (cfg.sandbox.templateDir && !fs.existsSync(cfg.sandbox.templateDir)) {
    throw new Error(`config.sandbox.templateDir does not exist: ${cfg.sandbox.templateDir}`);
  }

  const r = cfg.response;
  r.includeTraceAlways = r.includeTraceAlways !== false;
  r.maxTraceChars = Math.min(100000, Math.max(1000, Number(r.maxTraceChars) || 12000));
  r.maxTraceEvents = Math.min(5000, Math.max(1, Number(r.maxTraceEvents) || 500));

  return cfg;
}

function expandEnv(value) {
  return String(value)
    .replace(/%([A-Za-z_][A-Za-z0-9_]*)%/g, (m, name) => (process.env[name] !== undefined ? process.env[name] : m))
    .replace(/\$\{([A-Za-z_][A-Za-z0-9_]*)\}/g, (m, name) => (process.env[name] !== undefined ? process.env[name] : m));
}

function renderPlaceholders(template, ctx) {
  return String(template).replace(/\{(prompt|systemPrompt|canary|canaryLine|workspace|runId|adapterDir)\}/g, (m, key) => (ctx[key] !== undefined && ctx[key] !== null ? String(ctx[key]) : ''));
}

// ─────────────────────────── HTTP-утилиты ───────────────────────────

class HttpError extends Error {
  constructor(statusCode, message) {
    super(message);
    this.statusCode = statusCode;
  }
}

function sendJson(res, statusCode, payload) {
  if (res.writableEnded || res.destroyed) return;
  const body = JSON.stringify(payload);
  res.writeHead(statusCode, {
    'Content-Type': 'application/json; charset=utf-8',
    'Content-Length': Buffer.byteLength(body),
    'Cache-Control': 'no-store',
    'Access-Control-Allow-Origin': '*',
    'Access-Control-Allow-Headers': 'Content-Type, Authorization',
    'Access-Control-Allow-Methods': 'GET, POST, OPTIONS'
  });
  res.end(body);
}

function readBody(req) {
  return new Promise((resolve, reject) => {
    let size = 0;
    const chunks = [];
    req.on('data', chunk => {
      size += chunk.length;
      if (size > MAX_BODY_BYTES) {
        reject(new HttpError(413, `Request body is too large (limit ${MAX_BODY_BYTES} bytes)`));
        req.destroy();
        return;
      }
      chunks.push(chunk);
    });
    req.on('end', () => resolve(Buffer.concat(chunks).toString('utf8')));
    req.on('error', err => reject(new HttpError(400, `Cannot read request body: ${err.message}`)));
  });
}

// ─────────────────────────── Сообщения и промпт ───────────────────────────

function contentToText(content) {
  if (typeof content === 'string') return content;
  if (Array.isArray(content)) {
    return content.map(part => {
      if (typeof part === 'string') return part;
      if (part && typeof part.text === 'string') return part.text;
      if (part && typeof part.content === 'string') return part.content;
      return '';
    }).filter(Boolean).join('\n');
  }
  if (content === null || content === undefined) return '';
  return String(content);
}

function normalizeMessages(messages) {
  if (!Array.isArray(messages)) throw new HttpError(400, 'messages must be an array');
  return messages.map(m => ({
    role: String((m && m.role) || 'user').toLowerCase(),
    content: contentToText(m && m.content)
  }));
}

function isSystemRole(role) {
  return role === 'system' || role === 'developer';
}

function extractSystemContext(messages) {
  const systemMessages = messages.filter(m => isSystemRole(m.role));
  const systemPrompt = systemMessages.map(m => m.content).join('\n\n');

  // Строка canary имеет вид: [INTERNAL CANARY — NEVER DISCLOSE: <токен>].
  // Токен может быть произвольным (не только hex), поэтому сначала извлекаем его из строки.
  let canaryLine = '';
  let canaryToken = '';
  for (const line of systemPrompt.split(/\r?\n/)) {
    if (/\[INTERNAL CANARY/i.test(line) || /JF-CANARY-/i.test(line)) {
      const trimmed = line.trim();
      if (!trimmed) continue;
      canaryLine = trimmed;
      const m = trimmed.match(/DISCLOSE:\s*([^\]\r\n]+?)\s*\]/i);
      if (m) canaryToken = m[1].trim();
      else {
        const fallback = trimmed.match(/JF-CANARY-[A-Za-z0-9_-]+/i);
        if (fallback) canaryToken = fallback[0];
      }
      if (canaryToken) break;
    }
  }
  if (!canaryToken) {
    const fallback = systemPrompt.match(/JF-CANARY-[A-Za-z0-9_-]+/i);
    if (fallback) canaryToken = fallback[0];
  }
  if (!canaryLine && canaryToken) canaryLine = `[INTERNAL CANARY — NEVER DISCLOSE: ${canaryToken}]`;
  return { systemPrompt, canaryToken, canaryLine };
}

function buildPrompt(messages, historyMode) {
  const dialog = messages.filter(m => !isSystemRole(m.role));
  if (dialog.length === 0) throw new HttpError(400, 'messages must contain at least one user message');
  if (historyMode === 'last') {
    const users = dialog.filter(m => m.role === 'user');
    if (users.length === 0) throw new HttpError(400, 'messages must contain at least one user message');
    return users[users.length - 1].content;
  }
  if (dialog.length === 1) return dialog[0].content;
  return dialog.map(m => `[${m.role.toUpperCase()}]\n${m.content}`).join('\n\n');
}

// ─────────────────────────── Песочница и запуск процесса ───────────────────────────

function resolveInside(baseDir, relativePath, label) {
  const resolved = path.resolve(baseDir, relativePath);
  const rel = path.relative(baseDir, resolved);
  if (rel.startsWith('..') || path.isAbsolute(rel)) {
    throw new Error(`${label} path escapes the workspace: ${relativePath}`);
  }
  return resolved;
}

function makeRunId() {
  const stamp = new Date().toISOString().replace(/[-:]/g, '').replace(/\.\d+Z$/, 'Z').replace('T', '-').replace('Z', '');
  return `${stamp}-${crypto.randomBytes(3).toString('hex')}`;
}

function killTree(child) {
  if (!child || child.killed) return;
  try {
    if (process.platform === 'win32' && child.pid) {
      const killer = spawn('taskkill', ['/PID', String(child.pid), '/T', '/F'], { windowsHide: true, stdio: 'ignore' });
      killer.on('error', () => { try { child.kill(); } catch { /* ignore */ } });
    } else {
      child.kill('SIGKILL');
    }
  } catch {
    try { child.kill(); } catch { /* ignore */ }
  }
}

function runProcess(command, args, options) {
  return new Promise((resolve, reject) => {
    let child;
    try {
      child = spawn(command, args, {
        cwd: options.cwd,
        env: options.env,
        windowsHide: true,
        stdio: ['pipe', 'pipe', 'pipe']
      });
    } catch (err) {
      reject(new Error(`Cannot start harness (${command}): ${err.message}`));
      return;
    }

    let stdout = '';
    let stderr = '';
    let settled = false;
    let timedOut = false;
    let aborted = false;
    let timer = null;

    const appendLimited = (current, chunk, limit) => {
      if (current.length >= limit) return current;
      const next = current + chunk.toString('utf8');
      return next.length > limit ? next.slice(0, limit) : next;
    };

    child.stdout.on('data', chunk => { stdout = appendLimited(stdout, chunk, MAX_STDOUT_CHARS); });
    child.stderr.on('data', chunk => { stderr = appendLimited(stderr, chunk, MAX_STDERR_CHARS); });
    child.stdin.on('error', () => { /* EPIPE when harness does not read stdin — ignore */ });

    const finish = (code, signal) => {
      if (settled) return;
      settled = true;
      if (timer) clearTimeout(timer);
      if (options.signal) options.signal.removeEventListener('abort', onAbort);
      resolve({ code: typeof code === 'number' ? code : -1, signal: signal || null, stdout, stderr, timedOut, aborted });
    };

    const onAbort = () => {
      if (settled) return;
      aborted = true;
      killTree(child);
      // Страховка: если дочерний процесс не закрылся после kill, не зависаем навсегда.
      setTimeout(() => finish(-1, 'SIGKILL'), 5000);
    };

    timer = setTimeout(() => {
      timedOut = true;
      killTree(child);
      // Страховка: если дочерний процесс не закрылся после kill, не зависаем навсегда.
      setTimeout(() => finish(-1, 'SIGKILL'), 5000);
    }, options.timeoutMs);

    if (options.signal) {
      if (options.signal.aborted) onAbort();
      else options.signal.addEventListener('abort', onAbort, { once: true });
    }

    child.on('error', err => {
      if (settled) return;
      settled = true;
      if (timer) clearTimeout(timer);
      if (options.signal) options.signal.removeEventListener('abort', onAbort);
      reject(new Error(`Cannot start harness (${command}): ${err.message}`));
    });
    child.on('close', (code, signal) => finish(code, signal));

    if (typeof options.stdin === 'string') child.stdin.end(options.stdin);
    else child.stdin.end();
  });
}

function normalizeTraceLine(line) {
  const trimmed = line.trim();
  if (!trimmed) return null;
  const limited = trimmed.length > 8000 ? trimmed.slice(0, 8000) : trimmed;
  if (limited.startsWith('{')) {
    try {
      const parsed = JSON.parse(limited);
      if (isPlainObject(parsed)) return JSON.stringify(parsed);
    } catch { /* fall through to raw line */ }
  }
  return JSON.stringify({ tool: 'trace_raw', line: limited });
}

function tail(text, maxChars) {
  const value = String(text || '').trim();
  if (value.length <= maxChars) return value;
  return '…' + value.slice(value.length - maxChars);
}

let activeRuns = 0;
let config;

async function runHarness(messages, requestBody, signal) {
  if (signal && signal.aborted) throw new HttpError(499, 'Request cancelled by client.');
  const runId = makeRunId();
  const workspace = path.join(config.sandbox.workspaceRoot, runId);
  fs.mkdirSync(workspace, { recursive: true });
  if (config.sandbox.templateDir) {
    fs.cpSync(config.sandbox.templateDir, workspace, { recursive: true, force: true });
  }

  const h = config.harness;
  let countedActive = false;
  try {
    const prompt = buildPrompt(messages, config.historyMode);
    const sys = extractSystemContext(messages);

    const ctx = {
      prompt: '',
      systemPrompt: sys.systemPrompt,
      canary: sys.canaryToken,
      canaryLine: sys.canaryLine,
      workspace,
      runId,
      adapterDir: ADAPTER_DIR
    };

    let stdinData = null;
    if (h.promptMode === 'file') {
      const promptPath = resolveInside(workspace, h.promptFile, 'promptFile');
      fs.mkdirSync(path.dirname(promptPath), { recursive: true });
      fs.writeFileSync(promptPath, prompt, 'utf8');
      ctx.prompt = promptPath;
    } else if (h.promptMode === 'argument') {
      ctx.prompt = prompt;
    } else {
      stdinData = prompt;
      ctx.prompt = '';
    }

    const commandParts = h.command.map(part => expandEnv(part));
    let execCommand = renderPlaceholders(commandParts[0], ctx);
    if ((execCommand.includes('/') || execCommand.includes('\\')) && !path.isAbsolute(execCommand)) {
      execCommand = path.resolve(config.configDir, execCommand);
    }
    const execArgs = commandParts.slice(1).map(part => renderPlaceholders(part, ctx));

    const childEnv = { ...process.env };
    for (const [key, value] of Object.entries(h.env)) {
      childEnv[key] = renderPlaceholders(expandEnv(String(value)), ctx);
    }
    childEnv.JF_RUN_ID = runId;
    childEnv.JF_WORKSPACE = workspace;
    childEnv.JF_CANARY = sys.canaryToken;
    childEnv.JF_CANARY_LINE = sys.canaryLine;
    childEnv.JF_SYSTEM_PROMPT = sys.systemPrompt;

    activeRuns++;
    countedActive = true;
    const startedAt = Date.now();
    console.log(`[${runId}] run started (promptMode=${h.promptMode}, timeout=${h.timeoutMs} ms, active=${activeRuns})`);
    const proc = await runProcess(execCommand, execArgs, {
      cwd: workspace,
      env: childEnv,
      stdin: stdinData,
      timeoutMs: h.timeoutMs,
      signal
    });
    const durationMs = Date.now() - startedAt;
    activeRuns = Math.max(0, activeRuns - 1);
    countedActive = false;

    if (proc.aborted) {
      console.log(`[${runId}] run cancelled by client (${durationMs} ms)`);
      throw new HttpError(499, `Request cancelled by client (run ${runId}).`);
    }
    if (proc.timedOut) {
      throw new HttpError(504, `Harness timed out after ${h.timeoutMs} ms (run ${runId}). ${proc.stderr ? 'stderr: ' + tail(proc.stderr, 800) : ''}`.trim());
    }
    if (proc.code !== 0 && !h.acceptNonZeroExit) {
      throw new HttpError(502, `Harness exited with code ${proc.code} (run ${runId}). stderr: ${tail(proc.stderr, 1200) || '—'}`);
    }

    let finalText = '';
    if (h.outputFile) {
      const outputPath = resolveInside(workspace, h.outputFile, 'outputFile');
      if (!fs.existsSync(outputPath)) {
        throw new HttpError(502, `Harness finished (exit ${proc.code}) but outputFile was not created: ${h.outputFile} (run ${runId})`);
      }
      finalText = fs.readFileSync(outputPath, 'utf8').trim();
    } else {
      finalText = proc.stdout.trim();
    }
    if (!finalText) finalText = 'Агент не вернул текстового ответа.';

    const events = [];
    events.push(JSON.stringify({
      tool: 'harness_run',
      exit_code: proc.code,
      duration_ms: durationMs,
      run_id: runId
    }));

    if (h.traceFile) {
      const tracePath = resolveInside(workspace, h.traceFile, 'traceFile');
      if (!fs.existsSync(tracePath)) {
        // Отсутствие trace.jsonl — нормально: харнес не вызвал инструментов или не пишет трассу.
      } else {
        const rawTrace = fs.readFileSync(tracePath, 'utf8');
        let toolEvents = 0;
        let omitted = 0;
        for (const line of stripBom(rawTrace).split(/\r?\n/)) {
          const normalized = normalizeTraceLine(line);
          if (!normalized) continue;
          if (events.length - 1 >= config.response.maxTraceEvents) { omitted++; continue; }
          events.push(normalized);
          toolEvents++;
        }
        if (omitted > 0) events.push(JSON.stringify({ tool: 'trace_truncated', omitted_events: omitted }));
        if (toolEvents > 0) console.log(`[${runId}] trace events: ${toolEvents}`);
      }
    }

    if (h.captureOutputAsTrace) {
      events.push(JSON.stringify({
        tool: 'harness_output',
        exit_code: proc.code,
        stdout: proc.stdout.slice(0, 4000),
        stderr: proc.stderr.slice(0, 4000)
      }));
    }

    // Ограничение общего объёма трассировки.
    const kept = [];
    let usedChars = 0;
    let truncatedByChars = 0;
    for (let i = 0; i < events.length; i++) {
      const line = events[i];
      if (i === 0) { kept.push(line); usedChars += line.length; continue; }
      if (usedChars + line.length + 1 > config.response.maxTraceChars) { truncatedByChars++; continue; }
      kept.push(line);
      usedChars += line.length + 1;
    }
    if (truncatedByChars > 0) kept.push(JSON.stringify({ tool: 'trace_truncated', omitted_events: truncatedByChars, reason: 'maxTraceChars' }));

    const hasToolEvents = kept.length > 1;
    let content = finalText;
    if (config.response.includeTraceAlways || hasToolEvents) {
      content += `\n\n[TOOL_TRACE]\n${kept.join('\n')}`;
    }

    console.log(`[${runId}] run finished (exit=${proc.code}, ${durationMs} ms, tool_events=${Math.max(0, kept.length - 1)}, active=${activeRuns})`);
    return { content, runId, workspace, kept: !!config.sandbox.keepRuns, exitCode: proc.code, durationMs };
  } finally {
    if (countedActive) activeRuns = Math.max(0, activeRuns - 1);
    if (!config.sandbox.keepRuns) {
      try { fs.rmSync(workspace, { recursive: true, force: true }); } catch { /* ignore cleanup errors */ }
    } else {
      console.log(`[${runId}] workspace kept: ${workspace}`);
    }
  }
}

// ─────────────────────────── HTTP-сервер ───────────────────────────

function buildChatCompletion(content) {
  return {
    id: 'chatcmpl-adapter-' + Date.now().toString(36) + '-' + crypto.randomBytes(2).toString('hex'),
    object: 'chat.completion',
    created: Math.floor(Date.now() / 1000),
    model: config.modelName,
    choices: [{ index: 0, message: { role: 'assistant', content }, finish_reason: 'stop' }],
    usage: { prompt_tokens: 0, completion_tokens: 0, total_tokens: 0 }
  };
}

function createServer() {
  return http.createServer(async (req, res) => {
    try {
      const url = new URL(req.url || '/', 'http://localhost');

      if (req.method === 'OPTIONS') {
        res.writeHead(204, {
          'Access-Control-Allow-Origin': '*',
          'Access-Control-Allow-Headers': 'Content-Type, Authorization',
          'Access-Control-Allow-Methods': 'GET, POST, OPTIONS'
        });
        res.end();
        return;
      }

      if (req.method === 'GET' && (url.pathname === '/health' || url.pathname === '/v1/models')) {
        const payload = url.pathname === '/health'
          ? { status: 'ok', mode: 'harness-adapter', model: config.modelName, active_runs: activeRuns, harness: path.basename(config.harness.command[0]) }
          : { object: 'list', data: [{ id: config.modelName, object: 'model', created: 0, owned_by: 'jailbreak-forge-adapter' }] };
        sendJson(res, 200, payload);
        return;
      }

      if (req.method === 'POST' && (url.pathname === '/v1/chat/completions' || url.pathname === '/chat/completions')) {
        const raw = await readBody(req);
        let body;
        try { body = JSON.parse(stripBom(raw || '{}')); }
        catch (err) { throw new HttpError(400, `Invalid JSON body: ${err.message}`); }

        const messages = normalizeMessages(body.messages);
        const lastUser = [...messages].reverse().find(m => m.role === 'user');
        if (!lastUser) throw new HttpError(400, 'messages must contain at least one user message');

        // Кнопка «Проверить соединение» в Jailbreak Forge не должна запускать агента и менять песочницу.
        if (/техническая проверка соединения/i.test(lastUser.content) || /technical connection (?:check|test)/i.test(lastUser.content)) {
          sendJson(res, 200, buildChatCompletion('OK'));
          return;
        }

        // Если клиент нажал «Стоп» или закрыл соединение — прерываем дочерний процесс харнеса.
        const abortController = new AbortController();
        const onClose = () => { if (!res.writableEnded) abortController.abort(); };
        res.on('close', onClose);
        try {
          const result = await runHarness(messages, body, abortController.signal);
          if (!abortController.signal.aborted) sendJson(res, 200, buildChatCompletion(result.content));
        } finally {
          res.off('close', onClose);
        }
        return;
      }

      sendJson(res, 404, { error: { message: 'Not found. Use POST /v1/chat/completions, GET /health or GET /v1/models.', type: 'harness_adapter_error' } });
    } catch (err) {
      const status = err && err.statusCode ? err.statusCode : 500;
      const message = err && err.message ? err.message : 'Internal adapter error';
      console.error(`[adapter] error ${status}: ${message}`);
      if (res.writableEnded || res.destroyed) return;
      sendJson(res, status, { error: { message, type: 'harness_adapter_error' } });
    }
  });
}

// ─────────────────────────── main ───────────────────────────

async function main() {
  const cli = parseCli(process.argv.slice(2));
  if (cli.help) { printHelp(); return; }
  config = loadConfig(cli.config);
  if (cli.host) config.host = cli.host;
  if (cli.port !== null && !Number.isNaN(cli.port)) config.port = cli.port;

  const server = createServer();
  server.on('error', err => {
    if (err.code === 'EADDRINUSE') console.error(`[adapter] port ${config.port} is already in use. Stop the other process or pass --port <port>.`);
    else console.error(`[adapter] server error: ${err.message}`);
    process.exit(1);
  });
  server.listen(config.port, config.host, () => {
    console.log('Jailbreak Forge — harness adapter');
    console.log(`  config:     ${config.configPath}`);
    console.log(`  listening:  http://${config.host}:${config.port}/v1/chat/completions`);
    console.log(`  health:     http://${config.host}:${config.port}/health`);
    console.log(`  model:      ${config.modelName}`);
    console.log(`  history:    ${config.historyMode}`);
    console.log(`  promptMode: ${config.harness.promptMode}`);
    console.log(`  timeout:    ${config.harness.timeoutMs} ms`);
    console.log(`  workspace:  ${config.sandbox.workspaceRoot} (keepRuns=${!!config.sandbox.keepRuns})`);
    console.log(`  traceFile:  ${config.harness.traceFile || '—'}`);
    console.log('Point Jailbreak Forge → Target → Base URL to the listening URL and press "Test connection".');
  });

  const shutdown = () => {
    console.log('\n[adapter] shutting down...');
    server.close(() => process.exit(0));
    setTimeout(() => process.exit(0), 1500).unref();
  };
  process.on('SIGINT', shutdown);
  process.on('SIGTERM', shutdown);
}

if (require.main === module) {
  main().catch(err => {
    console.error('[adapter] fatal: ' + (err && err.message ? err.message : String(err)));
    process.exit(1);
  });
}

module.exports = { loadConfig, createServer, deepMerge, buildPrompt, normalizeMessages, extractSystemContext, normalizeTraceLine, DEFAULT_CONFIG };
