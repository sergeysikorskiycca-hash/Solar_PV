let lastSentSignature = "";
let debounceTimer = null;
let initialized = false;

const isChatVoiceSidebar = () => new URL(location.href).searchParams.get("chat_voice_sidebar") === "1";

function latestAssistantMessage() {
  const messages = Array.from(document.querySelectorAll('[data-message-author-role="assistant"]'));
  return messages.length ? messages[messages.length - 1] : null;
}

function isGenerating() {
  return !!document.querySelector('button[aria-label*="Stop generating"], button[data-testid="stop-button"]');
}

function extractText(node) {
  if (!node) return "";
  return (node.innerText || node.textContent || "").trim();
}

function scheduleRead() {
  if (!initialized) {
    const current = latestAssistantMessage();
    lastSentSignature = current ? extractText(current) : "";
    initialized = true;
    return;
  }
  if (debounceTimer) clearTimeout(debounceTimer);
  debounceTimer = setTimeout(() => {
    if (isGenerating()) {
      scheduleRead();
      return;
    }
    const node = latestAssistantMessage();
    const text = extractText(node);
    if (!text || text === lastSentSignature) return;
    lastSentSignature = text;
    browser.runtime.sendMessage({
      type: "assistant_message",
      text,
      source: isChatVoiceSidebar() ? "sidebar" : "tab"
    }).catch(() => {});
  }, 1100);
}

function insertText(message) {
  if (message?.type !== "fill_composer" || typeof message.text !== "string") return;
  const sidebar = isChatVoiceSidebar();
  if (message.target === "sidebar" && !sidebar) return;
  if (message.target === "tab" && sidebar) return;

  const editor = document.querySelector('[data-testid="composer-text-input"]')
    || document.querySelector('div[contenteditable="true"]')
    || document.querySelector('textarea');
  if (!editor) {
    browser.runtime.sendMessage({
      type: "bridge_error",
      message: sidebar
        ? "В боковой панели не найдено поле ввода ChatGPT."
        : "В выбранной вкладке не найдено поле ввода ChatGPT."
    }).catch(() => {});
    return;
  }

  editor.focus();
  if (editor.tagName === "TEXTAREA") {
    const setter = Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype, "value")?.set;
    setter?.call(editor, message.text);
    editor.dispatchEvent(new Event("input", { bubbles: true }));
  } else {
    document.execCommand("selectAll", false);
    document.execCommand("insertText", false, message.text);
    editor.dispatchEvent(new InputEvent("input", {
      bubbles: true, inputType: "insertText", data: message.text
    }));
  }
}

const observer = new MutationObserver(scheduleRead);
observer.observe(document.documentElement, { childList: true, subtree: true, characterData: true });

browser.runtime.onMessage.addListener(message => {
  if (message?.type === "fill_composer") insertText(message);
});

scheduleRead();