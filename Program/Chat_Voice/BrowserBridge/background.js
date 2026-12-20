const SOCKET_URL = "ws://127.0.0.1:17891/";
let socket = null;
let reconnectTimer = null;

function connect() {
  if (socket && (socket.readyState === WebSocket.OPEN || socket.readyState === WebSocket.CONNECTING)) return;
  try {
    socket = new WebSocket(SOCKET_URL);
    socket.onopen = () => {
      browser.tabs.query({ url: ["https://chatgpt.com/*", "https://chat.openai.com/*"] })
        .then(tabs => tabs.forEach(tab => browser.tabs.sendMessage(tab.id, { type: "bridge_connected" }).catch(() => {})));
    };
    socket.onmessage = async event => {
      let message;
      try { message = JSON.parse(event.data); } catch { return; }
      if (message.type !== "fill_composer" || typeof message.text !== "string") return;
      const tabs = await browser.tabs.query({ url: ["https://chatgpt.com/*", "https://chat.openai.com/*"] });
      const active = tabs.find(tab => tab.active) || tabs[0];
      if (active) browser.tabs.sendMessage(active.id, message).catch(() => {});
    };
    socket.onclose = scheduleReconnect;
    socket.onerror = () => { try { socket.close(); } catch {} };
  } catch {
    scheduleReconnect();
  }
}

function scheduleReconnect() {
  if (reconnectTimer) clearTimeout(reconnectTimer);
  reconnectTimer = setTimeout(connect, 1500);
}

browser.runtime.onMessage.addListener(message => {
  if (message?.type === "assistant_message" && socket?.readyState === WebSocket.OPEN)
    socket.send(JSON.stringify(message));
  if (message?.type === "bridge_status")
    return Promise.resolve({ connected: socket?.readyState === WebSocket.OPEN });
});

connect();