// Раскладывает плоский список комментариев в ветки. Сайт отдаёт страницы по времени, ответы связаны через parentId.
import type { Comment } from '../bridge/types';

export interface Thread {
  root: Comment;
  replies: Comment[]; // от старых к новым, как читают переписку
}

export function buildThreads(items: Comment[]): Thread[] {
  const byId = new Map(items.map((c) => [c.id, c]));

  // Корень ветки: идём вверх по parentId, пока родитель загружен. Счётчик защищает от цикла в данных.
  const rootOf = (c: Comment): Comment => {
    let cur = c;
    for (let i = 0; i < 50 && cur.parentId; i++) {
      const parent = byId.get(cur.parentId);
      if (!parent) break;
      cur = parent;
    }
    return cur;
  };

  const threads = new Map<string, Thread>();
  const order: string[] = [];
  for (const c of items) {
    const root = rootOf(c);
    let th = threads.get(root.id);
    if (!th) { th = { root, replies: [] }; threads.set(root.id, th); order.push(root.id); }
    if (c.id !== root.id) th.replies.push(c);
  }
  for (const th of threads.values()) {
    th.replies.sort((a, b) => a.date.localeCompare(b.date));
  }
  return order.map((id) => threads.get(id)!);
}
