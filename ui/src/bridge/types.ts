// Контракт данных между интерфейсом и C#. Парсер flightsim.to заполняет эти типы.

export type Sim = 'MSFS2020' | 'MSFS2024';
export type SimFilter = 'all' | Sim;
// Фильтр каталога. Карточка может быть и «other» (например, избранное или загрузка из другой категории сайта)
export type Category = 'livery' | 'aircraftMod' | 'aircraft' | 'utility';
export type CardCategory = Category | 'other';
// Значения совпадают с сортировками сайта: popular, trending, newest, updated, most_downloaded, rating, most_liked
export type SortKey = 'popular' | 'trending' | 'newest' | 'updated' | 'downloads' | 'rating' | 'liked';

// Карточка из списка flightsim.to (fetch-addons). Лайков в списке нет — они приходят только в подробностях.
export interface AddonCard {
  id: string;
  slug: string;
  title: string;
  author: string;
  thumbnailUrl: string;
  sims: Sim[];
  category: CardCategory;
  aircraft: string;      // для какого самолёта (baseProduct); '' — не привязан к самолёту
  downloads: number;
  rating: number;        // 0..5
  ratingCount: number;
  sizeBytes: number;     // размер основного файла; C# переводит из строки «8.66 MB»
  version: string;
  isPremium: boolean;    // для скачивания нужен Premium-аккаунт flightsim.to
  isNew: boolean;
  updatedAt: string;     // ISO
}

// Адреса задаёт C#: thumbUrl — уменьшенная копия для миниатюр, url — полный размер.
// Если у сайта один размер, оба поля могут совпадать.
export interface GalleryImage {
  url: string;
  thumbUrl: string;
}

export interface VersionEntry {
  version: string;
  date: string;          // ISO
  changelog: string;     // обычный текст, переводы строк \r\n
}

export interface AddonDetails extends AddonCard {
  images: GalleryImage[];
  descriptionHtml: string; // HTML с сайта — санитизировать перед выводом
  likeCount: number;
  commentCount: number;
  commentsDisabled: boolean;
  downloadsDisabled: boolean; // автор закрыл скачивание (stopDownloads)
  ratings: Record<1 | 2 | 3 | 4 | 5, number>; // сколько оценок каждого достоинства
  versions: VersionEntry[];   // новые сверху
  tags: string[];
  airline: string | null;
  createdAt: string;
  sourceUrl: string;
  aircraftSlug?: string; // slug самолёта на сайте; '' — не привязан
}

// Комментарии грузятся отдельно (20 на страницу, новые сверху). Ответы связаны через parentId;
// родитель может оказаться на другой странице — тогда ответ показывается как обычный комментарий.
export interface Comment {
  id: string;
  parentId: string | null;
  author: string;
  avatarUrl: string;
  text: string;           // обычный текст, не HTML
  date: string;           // ISO
  rating: number | null;  // 1..5 или null, если автор не ставил оценку
  kind: string | null;    // метка сайта: 'feedback', 'bug', ... или null
  likes: number;
}

export interface CommentsSummary {
  text: string;           // краткое резюме комментариев, которое сайт генерирует сам
  lang: string;           // язык текста: сайт отдаёт en, de, fr
  date: string;
}

export interface CommentsPage {
  items: Comment[];
  page: number;           // с 0
  totalPages: number;
  total: number;
  summary: CommentsSummary | null; // только на первой странице
}

// Файл для скачивания. id 0 — «Main Download»; бывают отдельные файлы под 2020 и 2024 и конфигурации
export interface AddonFile {
  id: number;
  title: string;          // fileTitle: «Main Download», «2024 Version», «Configuration Files»
  fileName: string;
  sizeBytes: number;
  version: string;
}

export type DownloadState =
  | { kind: 'idle' }
  | { kind: 'queued' }
  | { kind: 'downloading'; percent: number; speed: number } // speed: байт/с
  | { kind: 'extracting' }
  | { kind: 'waitingSite'; message?: string }                    // сайт просит проверку: открыто окно flightsim.to
  | { kind: 'installed'; message?: string; path?: string }       // path: программа или файлы для OC3 из того же архива лежат в Загрузках
  | { kind: 'saved'; message: string; path: string }             // в Community не ставится, файлы сохранены в Загрузки
  | { kind: 'updateAvailable' }
  | { kind: 'error'; message: string };

// Запись очереди/истории загрузок: карточка нужна, чтобы нарисовать строку без повторного запроса
export interface DownloadEntry {
  card: AddonCard;
  state: DownloadState;
}

// Пакет в папке Community
export interface InstalledPackage {
  folder: string;           // имя папки — по нему удаляем
  title: string;
  sim: Sim;
  version: string | null;   // null, если у пакета нет данных (поставлен не через приложение)
  sizeBytes: number;        // -1 — ещё считается, значение придёт событием installed.size
  addonId: string | null;   // id на flightsim.to, если известен
  // community — папка в Community; pmdg — ливрея внутри общего пакета PMDG; downloads — папка в Загрузках приложения (установщик, программа)
  kind?: 'community' | 'pmdg' | 'downloads';
}

// Настройки, которыми владеет C#. Путь null — не задан.
export interface AppSettings {
  community2024: string | null;   // обязателен для установки аддонов под MSFS 2024
  community2020: string | null;   // необязателен
  preferredSim: Sim;              // куда ставить аддоны, которые подходят обоим симуляторам
  imageCacheBytes: number;        // размер дискового кэша картинок
  downloadsDir: string;           // куда попадает то, что не ставится в Community
}

export interface CatalogQuery {
  search: string;
  sim: SimFilter;
  category: Category | 'all';
  aircraft: string | 'all';   // значение из facets.aircraft (slug самолёта на сайте)
  sort: SortKey;
  freeOnly?: boolean;   // скрыть платные (Premium) аддоны
  page: number;      // с 0
  pageSize: number;
}

export interface CatalogPage {
  items: AddonCard[];
  total: number;
  hasMore: boolean;
}

export interface CatalogFacets {
  aircraft: { value: string; label: string; count?: number }[];
}

// Сообщения интерфейс → C#
export type OutMessage =
  | { type: 'window.minimize' }
  | { type: 'window.maximizeToggle' }
  | { type: 'window.close' }
  | { type: 'settings.setLanguage'; payload: { lang: 'ru' | 'en' } }
  | { type: 'favorites.toggle'; payload: { id: string; favorite: boolean; card: AddonCard } }
  // fileIds — выбранные файлы (id из addon.files, 0 — основной); sim — в какой Community ставить.
  // Интерфейс всегда подставляет оба поля, C# им доверяет, но проверяет, что путь для sim задан.
  | { type: 'download.start'; payload: { id: string; card: AddonCard; fileIds: number[]; sim: Sim } }
  | { type: 'download.cancel'; payload: { id: string } }
  // Карточку открыли и читают: C# заранее грузит страницу аддона в окне сайта, чтобы проверка шла в фоне
  | { type: 'download.warm'; payload: { id: string } }
  // Открыть ссылку во внешнем браузере (WebView2 не должен уходить со страницы приложения)
  | { type: 'link.open'; payload: { url: string } }
  // Открыть в Проводнике папку из Загрузок приложения или Community (остальные пути C# отклоняет)
  | { type: 'folder.open'; payload: { path: string } };

// Запросы с ответом: тип → [аргумент, результат]
// Раздел «Тренды» сайта: тренд за последние days дней, категория и страница (с 0)
export interface TrendingQuery {
  days: number;
  category: Category | 'all';
  page: number;
  pageSize: number;
}

export interface ArchivesStatus { available: boolean; tool: string }
export interface ShortcutStatus { desktop: boolean; startMenu: boolean }
export interface PtpStatus { installed: boolean; version: string | null; source: string }

// Проверка обновлений: сколько аддонов спросили, на скольких сайт не ответил, у каких версия отличается
export interface UpdateReport {
  checked: number;
  failed: number;
  updates: { addonId: string; title: string; installed: string; latest: string }[];
}

export interface AccountStatus {
  loggedIn: boolean;
  name: string | null;
}

export interface RequestMap {
  'catalog.query': [CatalogQuery, CatalogPage];
  'catalog.facets': [void, CatalogFacets];
  'catalog.trending': [TrendingQuery, CatalogPage];
  'favorites.list': [void, AddonCard[]]; // новые сверху
  // slug нужен сайту в адресе запроса вместе с id (files/detail?id=&slug=)
  'addon.details': [{ id: string; slug: string }, AddonDetails];
  'addon.comments': [{ id: string; slug: string; page: number }, CommentsPage];
  'addon.files': [{ id: string }, AddonFile[]];
  // Похожие: тот же самолёт и тип (до 8 штук, самого аддона нет)
  'addon.related': [{ id: string; aircraft: string; category: CardCategory }, AddonCard[]];
  // Начальные состояния: что уже установлено или имеет обновление. Остальное — idle.
  'downloads.states': [void, DownloadEntry[]];
  'settings.get': [void, AppSettings];
  // Проверяет и сохраняет путь (null — сбросить). Если папка не подходит, промис отклоняется с понятным текстом
  'settings.setPath': [{ sim: Sim; path: string | null }, AppSettings];
  // Системный диалог выбора папки; null — пользователь отменил
  'settings.setPreferredSim': [{ sim: Sim }, AppSettings];
  'settings.pickFolder': [{ sim: Sim }, string | null];
  // Ищет стандартные места установки (Steam, Microsoft Store), сохраняет найденное
  'settings.detect': [void, { settings: AppSettings; found: Sim[] }];
  'settings.clearImageCache': [void, AppSettings];
  // Вошёл ли пользователь на flightsim.to. login открывает окно сайта и возвращается, когда его закрыли
  'account.status': [void, AccountStatus];
  'account.login': [void, AccountStatus];
  // Чем распаковываются RAR и 7z (7-Zip или tar.exe из Windows)
  'archives.status': [void, ArchivesStatus];
  'shortcut.status': [void, ShortcutStatus];
  'shortcut.create': [{ place: 'desktop' | 'startMenu' }, ShortcutStatus];
  'ptp.status': [void, PtpStatus];
  'ptp.install': [void, PtpStatus];
  'ptp.remove': [void, PtpStatus];
  'updates.check': [void, UpdateReport];
  'installed.list': [void, InstalledPackage[]];
  // Удаляет папку из Community; при ошибке промис отклоняется с текстом
  'installed.remove': [{ folder: string; sim: Sim }, void]; // одно и то же имя папки может быть в Community обоих симуляторов
}

// События C# → интерфейс (приходят без id запроса)
// card — для id, которых интерфейс ещё не видел (например, загрузка, начатая до перезапуска)
export type InEvent =
  | { type: 'download.state'; payload: { id: string; state: DownloadState; card?: AddonCard } }
  // Размер папки в Community считается долго, поэтому приходит позже списка
  | { type: 'installed.size'; payload: { sim: Sim; folder: string; sizeBytes: number } };
