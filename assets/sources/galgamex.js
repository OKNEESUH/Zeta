/* GalgameX: Nuxt SSR catalogue. Feeds/search/detail read the __NUXT_DATA__ payload. */
(function () {
  const BASE = 'https://www.galgamex.net';
  const fail = () => Park.error('PARSE', '游戏站点返回的数据无效');
  const notFound = () => Park.error('NOT_FOUND', '内容不存在或已被删除');
  const loginRequired = () => Park.error('LOGIN_REQUIRED', '该游戏需要登录，请在应用内登录 GalgameX 后重试');
  const unsupported = label => Park.error('UNSUPPORTED', label);
  const idOf = value => { const id = String(value); if (!/^[0-9]{1,10}$/.test(id)) throw fail(); return id; };

  // Extract the inline __NUXT_DATA__ JSON array (Nuxt 3 SSR payload).
  function payloadOf(html) {
    const match = /<script[^>]*id="__NUXT_DATA__"[^>]*>([\s\S]*?)<\/script>/.exec(html);
    if (!match) return null;
    let payload; try { payload = JSON.parse(match[1]); } catch (_) { return null; }
    return Array.isArray(payload) ? payload : null;
  }
  // Nuxt payload reference rules: an integer n with 0 <= n < length points at payload[n];
  // everything else (strings, negatives, out-of-range) is a literal. Vue reactive
  // wrappers ["ShallowReactive", n] / ["Reactive", n] / ["Ref", n] resolve one step further.
  function resolve(payload, node, depth, seen) {
    if (depth > 90) return node;
    if (Array.isArray(node)) {
      if (node.length === 2 && typeof node[0] === 'string' && /^(ShallowReactive|Reactive|Ref|ShallowRef|readonly)$/.test(node[0]) &&
          Number.isInteger(node[1]) && node[1] >= 0 && node[1] < payload.length) {
        return resolve(payload, payload[node[1]], depth + 1, seen);
      }
      if (seen.has(node)) return node;
      seen.add(node);
      const out = node.map(e => resolve(payload, e, depth + 1, seen));
      seen.delete(node);
      return out;
    }
    if (typeof node === 'number' && Number.isInteger(node) && node >= 0 && node < payload.length) {
      const target = payload[node];
      if (target === null || typeof target === 'number' || typeof target === 'string' || typeof target === 'boolean') return target;
      return resolve(payload, target, depth + 1, seen);
    }
    if (node && typeof node === 'object') {
      if (seen.has(node)) return node;
      seen.add(node);
      const out = {};
      for (const [k, v] of Object.entries(node)) out[k] = resolve(payload, v, depth + 1, seen);
      seen.delete(node);
      return out;
    }
    return node;
  }
  // Find the resolved state object whose key starts with `prefix + ':'`.
  function stateOf(payload, prefix) {
    for (const entry of payload) {
      if (!entry || typeof entry !== 'object' || Array.isArray(entry)) continue;
      for (const [key, value] of Object.entries(entry)) {
        if (!key.startsWith(prefix + ':')) continue;
        const resolved = resolve(payload, value, 0, new Set());
        if (resolved && typeof resolved === 'object' && !Array.isArray(resolved)) return resolved;
      }
    }
    return null;
  }
  // List state can nest under `.data` or expose items directly.
  const listData = state => {
    const data = state?.data && typeof state.data === 'object' ? state.data : state;
    return Array.isArray(data?.items) ? data : null;
  };

  const sorts = ['published', 'rating', 'downloads'];
  const filters = [
    {key: 'sort', label: '排序', type: 'select', default: 'published', values:
      sorts.map((value, i) => ({value, label: ['最新发布', '评分', '下载量'][i]}))},
  ];
  const coverUrl = g => g.coverThumbnailUrl || g.landscapeThumbnailUrl || g.portraitThumbnailUrl || g.coverUrl || '';
  const item = g => ({ id: String(g.id), title: g.title || g.alternativeTitle || '',
    subtitle: typeof g.alternativeTitle === 'string' && g.alternativeTitle !== g.title ? g.alternativeTitle : '',
    cover: coverUrl(g), coverAspect: (g.portraitThumbnailUrl || g.coverThumbnailUrl) ? 0.67 : 16 / 9,
    rating: typeof g.averageRating === 'number' ? g.averageRating : undefined,
    uploaded: String(g.releaseDate || ''), tags: [], mediaKind: 'game', contentDomain: 'game', contentRating: 'unknown' });

  Park.register({
    i18n: {
      "zh-Hant": {"GalgameX 账号": "GalgameX 帳號", "游戏站点返回的数据无效": "遊戲站台傳回的資料無效", "内容不存在或已被删除": "內容不存在或已被刪除", "该游戏需要登录，请在应用内登录 GalgameX 后重试": "該遊戲需要登入，請在應用程式內登入 GalgameX 後重試", "部分游戏需要登录；打开网页后点击右上角账号按钮登录，完成后返回重试。Cookie 仅保存在本机。": "部分遊戲需要登入；開啟網頁後點擊右上角帳號按鈕登入，完成後返回重試。Cookie 僅儲存在本機。", "评论暂不可用": "評論暫不可用", "资源下载暂不可用": "資源下載暫不可用", "互动暂不可用": "互動暫不可用", "筛选参数无效": "篩選參數無效"},
      "ja": {"GalgameX 账号": "GalgameX アカウント", "游戏站点返回的数据无效": "ゲームサイトが無効なデータを返しました", "内容不存在或已被删除": "コンテンツが存在しないか削除されました", "该游戏需要登录，请在应用内登录 GalgameX 后重试": "このゲームにはログインが必要です。アプリ内で GalgameX にログインして再試行してください", "部分游戏需要登录；打开网页后点击右上角账号按钮登录，完成后返回重试。Cookie 仅保存在本机。": "一部のゲームはログインが必要です。ページ右上のアカウントボタンでログイン後、戻って再試行してください。Cookie は端末内にのみ保存されます。", "评论暂不可用": "コメントは現在ご利用いただけません", "资源下载暂不可用": "リソースのダウンロードは現在ご利用いただけません", "互动暂不可用": "インタラクションは現在ご利用いただけません", "筛选参数无效": "フィルタパラメータが無効です"},
      "ko": {"GalgameX 账号": "GalgameX 계정", "游戏站点返回的数据无效": "게임 사이트가 잘못된 데이터를 반환했습니다", "内容不存在或已被删除": "콘텐츠가 없거나 삭제되었습니다", "该游戏需要登录，请在应用内登录 GalgameX 后重试": "이 게임은 로그인이 필요합니다. 앱에서 GalgameX에 로그인한 후 다시 시도하세요", "部分游戏需要登录；打开网页后点击右上角账号按钮登录，完成后返回重试。Cookie 仅保存在本机。": "일부 게임은 로그인이 필요합니다. 웹페이지 오른쪽 위 계정 버튼으로 로그인 후 돌아와 다시 시도하세요. 쿠키는 이 기기에만 저장됩니다.", "评论暂不可用": "댓글을 사용할 수 없습니다", "资源下载暂不可用": "자료 다운로드를 사용할 수 없습니다", "互动暂不可用": "상호작용을 사용할 수 없습니다", "筛选参数无效": "필터 매개변수가 잘못되었습니다"},
      "en": {"GalgameX 账号": "GalgameX account", "游戏站点返回的数据无效": "The game site returned invalid data", "内容不存在或已被删除": "Content missing or deleted", "该游戏需要登录，请在应用内登录 GalgameX 后重试": "This game requires sign-in. Sign in to GalgameX within the app, then retry", "部分游戏需要登录；打开网页后点击右上角账号按钮登录，完成后返回重试。Cookie 仅保存在本机。": "Some games require sign-in. Open the page and use the account button at the top right, then return and retry. Cookies stay on this device.", "评论暂不可用": "Comments are unavailable", "资源下载暂不可用": "Resource downloads are unavailable", "互动暂不可用": "Interactions are unavailable", "筛选参数无效": "Invalid filter parameters"},
      "es": {"GalgameX 账号": "Cuenta de GalgameX", "游戏站点返回的数据无效": "El sitio de juegos devolvió datos no válidos", "内容不存在或已被删除": "El contenido no existe o fue eliminado", "该游戏需要登录，请在应用内登录 GalgameX 后重试": "Este juego requiere iniciar sesión. Accede a GalgameX desde la app y reinténtalo", "部分游戏需要登录；打开网页后点击右上角账号按钮登录，完成后返回重试。Cookie 仅保存在本机。": "Algunos juegos requieren iniciar sesión. Usa el botón de cuenta arriba a la derecha y vuelve a intentarlo. Las cookies solo se guardan en este dispositivo.", "评论暂不可用": "Comentarios no disponibles", "资源下载暂不可用": "Descargas de recursos no disponibles", "互动暂不可用": "Interacciones no disponibles", "筛选参数无效": "Parámetros de filtro no válidos"},
      "ru": {"GalgameX 账号": "Аккаунт GalgameX", "游戏站点返回的数据无效": "Сайт игр вернул недействительные данные", "内容不存在或已被删除": "Контент отсутствует или удалён", "该游戏需要登录，请在应用内登录 GalgameX 后重试": "Для этой игры нужен вход. Войдите в GalgameX через приложение и повторите попытку", "部分游戏需要登录；打开网页后点击右上角账号按钮登录，完成后返回重试。Cookie 仅保存在本机。": "Некоторые игры требуют входа. Нажмите кнопку аккаунта справа вверху страницы, войдите и повторите попытку. Cookie хранятся только на устройстве.", "评论暂不可用": "Комментарии недоступны", "资源下载暂不可用": "Загрузка ресурсов недоступна", "互动暂不可用": "Взаимодействия недоступны", "筛选参数无效": "Недействительные параметры фильтра"},
      "ar": {"GalgameX 账号": "حساب GalgameX", "游戏站点返回的数据无效": "أعاد موقع الألعاب بيانات غير صالحة", "内容不存在或已被删除": "المحتوى غير موجود أو محذوف", "该游戏需要登录，请在应用内登录 GalgameX 后重试": "تتطلب هذه اللعبة تسجيل الدخول. سجّل الدخول إلى GalgameX داخل التطبيق ثم أعد المحاولة", "部分游戏需要登录；打开网页后点击右上角账号按钮登录，完成后返回重试。Cookie 仅保存在本机。": "تتطلب بعض الألعاب تسجيل الدخول. افتح الصفحة واستخدم زر الحساب أعلى اليمين ثم عد وأعد المحاولة. تُحفظ ملفات تعريف الارتباط على هذا الجهاز فقط.", "评论暂不可用": "التعليقات غير متاحة", "资源下载暂不可用": "تنزيل الموارد غير متاح", "互动暂不可用": "التفاعلات غير متاحة", "筛选参数无效": "معلمات الفلتر غير صالحة"},
    },
    key: 'galgamex', name: 'GalgameX', version: '0.0.15', minAppVersion: '0.13.6', type: 'game', category: 'game', color: '#E984AE',
    description: '游戏目录、版本资源与直链和网盘渠道', homepage: BASE, language: 'chinese',
    domains: ['galgamex.net'],
    imageHeaders: {Referer: BASE + '/'},
    media: { mode: 'native', scope: 'session', origin: BASE },
    network: { mode: 'auto', vpnHint: true },
    linkPatterns: ['https?://(?:www\\.)?galgamex\\.net/game/([0-9]{1,10})'], idPattern: '^([0-9]{1,10})$', idExample: '7455',
    defaultFeed: 'ranking', feeds: [{ key: 'ranking', label: '本周热门' }, { key: 'latest', label: '最新发布', options: [...filters] }],
    searchFilters: filters,
    settings: [{ key: 'nsfw', type: 'switch', label: '显示 NSFW 内容', default: true }],
    account: {
      type: 'cookies', title: 'GalgameX 账号', required: false,
      hint: '部分游戏需要登录；打开网页后点击右上角账号按钮登录，完成后返回重试。Cookie 仅保存在本机。',
      loginUrl: BASE, cookieUrl: BASE + '/', requiredCookies: [],
      fields: [{key: 'cookie', label: 'Cookie', secret: true}],
      async login(values) {
        const cookies = {};
        if (values.cookie) {
          for (const part of String(values.cookie).split(';')) {
            const at = part.indexOf('=');
            if (at > 0) cookies[part.slice(0, at).trim()] = part.slice(at + 1).trim();
          }
        } else Object.assign(cookies, values);
        const safe = {};
        for (const [key, value] of Object.entries(cookies)) {
          if (/^[A-Za-z0-9_.-]{1,100}$/.test(key) && typeof value === 'string' && !/[\r\n;]/.test(value)) safe[key] = value;
        }
        if (!Object.keys(safe).length) throw loginRequired();
        await this.cookies.set(BASE + '/', safe);
        return {name: 'GalgameX'};
      },
      async logout() { await this.cookies.clear(BASE + '/'); },
      async status() { return {loggedIn: false}; },
    },
    async init() { this.detailCache = new Map(); },
    async page(path) { return this.http.text(BASE + path); },
    async list(keyword, values = {}) {
      const params = new URLSearchParams({view: 'catalog', sort: 'published'});
      if (keyword !== undefined && String(keyword).trim()) params.set('q', String(keyword).trim());
      const sort = values.sort || 'published';
      if (!sorts.includes(sort)) throw Park.error('CONFIG', '筛选参数无效');
      params.set('sort', sort);
      const html = await this.page('/games?' + params.toString());
      const payload = payloadOf(html);
      const data = payload ? listData(stateOf(payload, 'site-game-cover-wall')) : null;
      if (!data || !Number.isSafeInteger(Number(data.total)) || Number(data.total) < 0) throw fail();
      // 站点 SSR 仅渲染首页（48 条），offset 参数不被服务端采纳，故不再提供翻页。
      return {items: data.items.map(item), page: 1, total: Number(data.total), hasNext: false};
    },
    async feed(key, { page = 1, options = {} } = {}) {
      if (!Number.isInteger(page) || page < 1) throw Park.error('CONFIG', '分页参数无效');
      if (key === 'ranking') {
        if (page > 1) return { items: [], page, hasNext: false };
        const html = await this.page('/rankings');
        const payload = payloadOf(html);
        const data = payload ? listData(stateOf(payload, 'site-game-rankings')) : null;
        if (!data || !Array.isArray(data.items)) throw fail();
        return { items: data.items.map(item), page: 1, hasNext: false };
      }
      if (key !== 'latest' || page > 1) throw Park.error('CONFIG', '未知列表');
      return this.list(undefined, options);
    },
    async search({ keyword, page = 1, filters = {} }) {
      if (page > 1) return { items: [], page, hasNext: false };
      return this.list(String(keyword || '').trim(), filters);
    },
    async detail(id) {
      id = idOf(id);
      const cached = this.detailCache.get(id);
      if (cached && Date.now() - cached.time < 300000) return cached.data;
      const html = await this.page('/game/' + id);
      if (/<title>[^<]*404[^<]*<\/title>/i.test(html)) throw notFound();
      const payload = payloadOf(html);
      const game = payload ? stateOf(payload, 'site-game-detail')?.game : null;
      if (!game || String(game.id) !== id || typeof game.title !== 'string') throw fail();
      const banner = game.media?.banner || {};
      const data = { ...item(game), url: BASE + '/game/' + id,
        description: typeof game.description === 'string' ? game.description : '',
        authors: Array.isArray(game.companies) ? game.companies.map(c => c.name || '').filter(Boolean) : [],
        tags: [{ namespace: 'tags', label: '标签', tags: (game.tags || []).map(t => ({name: t.name, keyword: t.name})) }] };
      if (banner.thumbnailUrl) data.cover = banner.thumbnailUrl;
      this.detailCache.set(id, {time: Date.now(), data});
      while (this.detailCache.size > 32) this.detailCache.delete(this.detailCache.keys().next().value);
      return data;
    },
    async interaction() { throw unsupported('互动暂不可用'); },
    async comments() { throw unsupported('评论暂不可用'); },
    async resources() { throw unsupported('资源下载暂不可用'); },
    async gameResources() { throw unsupported('资源下载暂不可用'); },
    async resolveGameResource() { throw unsupported('资源下载暂不可用'); },
  });
})();

// 更新订阅维度由本站插件声明，保留原有浏览入口。
Park.enableUpdateSubscriptions(Park.__pending, {"dimensions":[{"key":"search","label":"搜索关键词","hint":"输入作品、作者或话题关键词"}]});
