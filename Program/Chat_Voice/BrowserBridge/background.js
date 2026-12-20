const SOCKET_URL = "ws://127.0.0.1:17891/";
const SIDEBAR_URL = "https://chatgpt.com/?chat_voice_sidebar=1";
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

      if (message.target === "sidebar") {
        // The extension-owned Firefox sidebar is a remote ChatGPT page, not a browser tab.
        browser.runtime.sendMessage({ type: "fill_composer", text: message.text, target: "sidebar" }).catch(() => {});
        return;
      }

      const tabs = await browser.tabs.query({ url: ["https://chatgpt.com/*", "https://chat.openai.com/*"] });
      const active = tabs.find(tab => tab.active) || tabs[0];
      if (active) {
        browser.tabs.sendMessage(active.id, {
          type: "fill_composer", text: message.text, target: "tab"
        }).catch(() => {});
      } else {
        browser.runtime.sendMessage({ type: "bridge_error", message: "Не найдена открытая вкладка ChatGPT." }).catch(() => {});
      }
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

browser.browserAction.onClicked.addListener(() => {
  // Opening the sidebar is permitted here because this handler is a direct toolbar click.
  browser.sidebarAction.open().catch(error => console.error("Не удалось открыть боковую панель:", error));
});

browser.sidebarAction.setPanel({ panel: SIDEBAR_URL })
  .catch(error => console.error("Не удалось назначить ChatGPT боковой панели:", error));

connect();