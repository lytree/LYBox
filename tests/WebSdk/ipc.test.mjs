import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import test from "node:test";
import vm from "node:vm";

const scriptPath = new URL("../../src/Plugin/LYBox.Plugin.Shared.Web/Rpc/Assets/ipc.js", import.meta.url);

async function loadBridge(messages) {
  const script = await readFile(scriptPath, "utf8");
  const context = {
    console,
    AbortController,
    setTimeout,
    clearTimeout,
    CustomEvent: class {
      constructor(type, options) {
        this.type = type;
        this.detail = options?.detail;
      }
    },
    invokeCSharpAction(message) {
      messages.push(message);
    },
    window: {
      dispatchEvent() {},
    },
  };
  vm.runInNewContext(script, context);
  return context.window.__lybox;
}

function sentMessages(messages, prefix) {
  return messages.filter(message => message.startsWith(prefix));
}

test("ipc timeout and AbortSignal send precise cancellation without affecting other calls", async () => {
  const messages = [];
  const bridge = await loadBridge(messages);
  const controller = new AbortController();

  const timedOut = bridge.invoke("Slow", null, { timeout: 5 });
  const aborted = bridge.invoke("Slow", null, { signal: controller.signal });
  const concurrent = bridge.invoke("Fast", null, {});
  const timeoutRejection = assert.rejects(timedOut, error => error.code === "timeout");
  const abortRejection = assert.rejects(aborted, error => error.code === "cancelled");
  controller.abort();

  await Promise.all([timeoutRejection, abortRejection]);

  const calls = sentMessages(messages, "C").map(message => JSON.parse(message.slice(1)));
  const cancellations = sentMessages(messages, "K").map(message => JSON.parse(message.slice(1)));
  assert.equal(calls.length, 3);
  assert.equal(cancellations.length, 2);
  assert.deepEqual(
    new Set(cancellations.map(message => message.id)),
    new Set([calls[0].id, calls[1].id]));
  assert.equal(cancellations.some(message => message.id === calls[2].id), false);

  bridge.resolve(calls[2].id, null, "fast-result");
  assert.equal(await concurrent, "fast-result");
});

test("ipc already-aborted signal rejects before sending a call", async () => {
  const messages = [];
  const bridge = await loadBridge(messages);
  const controller = new AbortController();
  controller.abort();

  await assert.rejects(bridge.invoke("Never", null, { signal: controller.signal }), error => error.code === "cancelled");
  assert.deepEqual(sentMessages(messages, "C"), [], JSON.stringify(messages));
  assert.equal(sentMessages(messages, "K").length, 0, JSON.stringify(messages));
});

test("ipc bootstrap emits variadic RPC arguments and bridge ready event", async () => {
  const messages = [];
  const events = [];
  const script = await readFile(scriptPath, "utf8");
  const context = {
    console,
    CustomEvent: class {
      constructor(type, options) {
        this.type = type;
        this.detail = options?.detail;
      }
    },
    invokeCSharpAction(message) {
      messages.push(message);
    },
    window: {
      dispatchEvent(event) {
        events.push(event);
      },
    },
  };

  vm.runInNewContext(script, context);
  context.window.__lybox.rpc("AddAsync", 3, 5);

  const call = messages.find(message => message.startsWith("C"));
  assert.ok(call);
  assert.equal(JSON.stringify(JSON.parse(call.slice(1)).args), "[3,5]");
  assert.equal(events.filter(event => event.type === "lybox:bridge-ready").length, 1);
  assert.equal(events[0].detail, context.window.__lybox);
});
