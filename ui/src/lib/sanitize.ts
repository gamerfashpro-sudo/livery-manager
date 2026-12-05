// Санитайзер HTML описаний с сайта: белый список тегов, никаких атрибутов, кроме безопасного href.
// Описание приходит из внешнего источника, поэтому в DOM оно попадает только после этой функции.

const ALLOWED = new Set([
  'P', 'BR', 'UL', 'OL', 'LI', 'STRONG', 'B', 'EM', 'I', 'H2', 'H3', 'H4', 'A', 'BLOCKQUOTE', 'CODE', 'HR', 'SPAN',
]);
// Эти теги удаляются вместе с содержимым (остальные неразрешённые — разворачиваются в свой текст)
const DROP = new Set([
  'SCRIPT', 'STYLE', 'IFRAME', 'OBJECT', 'EMBED', 'FORM', 'INPUT', 'BUTTON', 'TEXTAREA', 'SELECT',
  'LINK', 'META', 'BASE', 'SVG', 'MATH', 'TEMPLATE', 'NOSCRIPT', 'IMG', 'VIDEO', 'AUDIO', 'CANVAS',
]);

function safeHref(raw: string): string | null {
  try {
    const u = new URL(raw, 'https://flightsim.to/');
    return u.protocol === 'https:' || u.protocol === 'http:' ? u.href : null;
  } catch {
    return null;
  }
}

function clean(node: Node, out: Node, doc: Document) {
  node.childNodes.forEach((child) => {
    if (child.nodeType === Node.TEXT_NODE) {
      out.appendChild(doc.createTextNode(child.textContent ?? ''));
      return;
    }
    if (child.nodeType !== Node.ELEMENT_NODE) return; // комментарии и прочее — выбрасываем
    const el = child as Element;
    const tag = el.tagName.toUpperCase();
    if (DROP.has(tag)) return;
    if (!ALLOWED.has(tag)) { clean(el, out, doc); return; } // неизвестный тег: оставляем только текст внутри

    const copy = doc.createElement(tag.toLowerCase());
    if (tag === 'A') {
      const href = safeHref(el.getAttribute('href') ?? '');
      if (href) {
        copy.setAttribute('href', href);
        copy.setAttribute('rel', 'noopener noreferrer');
      }
    }
    clean(el, copy, doc);
    out.appendChild(copy);
  });
}

export function sanitizeHtml(html: string): string {
  // DOMParser не выполняет скрипты и не загружает ресурсы
  const parsed = new DOMParser().parseFromString(html, 'text/html');
  const holder = document.implementation.createHTMLDocument('');
  const root = holder.createElement('div');
  clean(parsed.body, root, holder);
  return root.innerHTML;
}
