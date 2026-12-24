/* PimpBunny：站内列表、搜索与原站播放器提供的媒体。 */
Park.register({
  i18n: {
    "zh-Hant": {
      "匹配方式":"匹配方式","标题与作者匹配":"標題與作者匹配","原站相关结果":"原站相關結果","筛选参数无效":"篩選參數無效",
      "此视频暂无可用下载地址": "此影片暫無可用下載位址",
      "PimpBunny 请求失败": "PimpBunny 請求失敗",
      "PimpBunny 页面解析失败": "無法解析 PimpBunny 頁面",
      "综合成人视频，支持推荐、分页、搜索、播放与可用视频下载": "綜合成人影片，支援推薦、分頁、搜尋、播放與可用影片下載",
    },
    ja: {
      "匹配方式":"一致方法","标题与作者匹配":"タイトルと作者で一致","原站相关结果":"原サイトの関連結果","筛选参数无效":"絞り込みパラメーターが無効です",
      "此视频暂无可用下载地址": "この動画には利用可能なダウンロード先がありません",
      "PimpBunny 请求失败": "PimpBunny のリクエストに失敗しました",
      "PimpBunny 页面解析失败": "PimpBunny のページを解析できません",
      "综合成人视频，支持推荐、分页、搜索、播放与可用视频下载": "成人動画のおすすめ、ページ送り、検索、再生、利用可能な動画のダウンロードに対応",
    },
    ko: {
      "匹配方式":"일치 방식","标题与作者匹配":"제목과 작성자 일치","原站相关结果":"원본 사이트 관련 결과","筛选参数无效":"잘못된 필터 매개변수",
      "此视频暂无可用下载地址": "이 영상에는 사용 가능한 다운로드 주소가 없습니다",
      "PimpBunny 请求失败": "PimpBunny 요청에 실패했습니다",
      "PimpBunny 页面解析失败": "PimpBunny 페이지를 분석하지 못했습니다",
      "综合成人视频，支持推荐、分页、搜索、播放与可用视频下载": "성인 영상 추천, 페이지 이동, 검색, 재생 및 이용 가능한 영상 다운로드 지원",
    },
    en: {
      "匹配方式":"Match mode","标题与作者匹配":"Match title and author","原站相关结果":"Site related results","筛选参数无效":"Invalid filter parameters",
      "此视频暂无可用下载地址": "No download address is available for this video",
      "PimpBunny 请求失败": "PimpBunny request failed",
      "PimpBunny 页面解析失败": "Could not parse the PimpBunny page",
      "综合成人视频，支持推荐、分页、搜索、播放与可用视频下载": "Adult video recommendations, pagination, search, playback and downloads of available videos",
    },
    es: {
      "匹配方式":"Modo de coincidencia","标题与作者匹配":"Coincidir con título y autor","原站相关结果":"Resultados relacionados del sitio","筛选参数无效":"Parámetros de filtro no válidos",
      "此视频暂无可用下载地址": "No hay una dirección de descarga disponible para este vídeo",
      "PimpBunny 请求失败": "Error en la solicitud a PimpBunny",
      "PimpBunny 页面解析失败": "No se pudo analizar la página de PimpBunny",
      "综合成人视频，支持推荐、分页、搜索、播放与可用视频下载": "Recomendaciones, paginación, búsqueda, reproducción y descarga de vídeos disponibles para adultos",
    },
    ru: {
      "匹配方式":"Режим совпадения","标题与作者匹配":"По названию и автору","原站相关结果":"Связанные результаты сайта","筛选参数无效":"Недопустимые параметры фильтра",
      "此视频暂无可用下载地址": "Для этого видео нет доступного адреса загрузки",
      "PimpBunny 请求失败": "Не удалось выполнить запрос к PimpBunny",
      "PimpBunny 页面解析失败": "Не удалось разобрать страницу PimpBunny",
      "综合成人视频，支持推荐、分页、搜索、播放与可用视频下载": "Рекомендации, страницы, поиск, воспроизведение и загрузка доступных видео для взрослых",
    },
    ar: {
      "匹配方式":"وضع المطابقة","标题与作者匹配":"مطابقة العنوان والمؤلف","原站相关结果":"نتائج الموقع ذات الصلة","筛选参数无效":"معلمات تصفية غير صالحة",
      "此视频暂无可用下载地址": "لا يتوفر عنوان تنزيل لهذا الفيديو",
      "PimpBunny 请求失败": "تعذر إرسال الطلب إلى PimpBunny",
      "PimpBunny 页面解析失败": "تعذر تحليل صفحة PimpBunny",
      "综合成人视频，支持推荐、分页、搜索、播放与可用视频下载": "توصيات فيديوهات للبالغين والتنقل بين الصفحات والبحث والتشغيل وتنزيل الفيديوهات المتاحة",
    },
  },
  key: 'pimpbunny', name: 'PimpBunny', version: '0.0.6', minAppVersion: '0.13.6', type: 'video', category: 'adult',
  color: '#E77A9B', language: 'zh', homepage: 'https://pimpbunny.com/zh/',
  description: '综合成人视频，支持推荐、分页、搜索、播放与可用视频下载',
  domains: ['pimpbunny.com'],
  media: {mode: 'native', origin: 'https://pimpbunny.com', scope: 'session'},
  network: {
    mode: 'browser', origin: 'https://pimpbunny.com',
    confirmation: {
      selector: '*:has(> img[alt="18+"])',
      readySelector: 'a[href^="/zh/videos/"], #videoplayer',
      auto: {clickSelector: 'button'},
      message: '站点年龄确认未自动完成，请重试',
    },
  },
  imageNetwork: {mode: 'browser', origin: 'https://pimpbunny.com', domains: ['pimpbunny.com']},
  imageHeaders: {Referer: 'https://pimpbunny.com/zh/'},
  idPattern: '^[A-Za-z0-9][A-Za-z0-9-]{0,179}$',
  linkPatterns: ['pimpbunny\\.com/zh/videos/([A-Za-z0-9][A-Za-z0-9-]{0,179})/?'],
  defaultFeed: 'featured',
  feeds: [
    {key: 'featured', label: '推荐'},
    {key: 'latest', label: '视频', options: [
      {key:'sort', label:'排序', default:'post_date', values:[
        {value:'post_date',label:'最新'}, {value:'video_viewed',label:'最多观看'}, {value:'rating',label:'评分最高'}]}]},
    {key: 'categories', label:'分类', options: [
      {key:'category',label:'分类',default:'',dynamic:true,values:[]},
      {key:'sort',label:'排序',default:'post_date',values:[
        {value:'post_date',label:'最新'}, {value:'video_viewed',label:'最多观看'}, {value:'rating',label:'评分最高'}]}]},
    {key: 'tags', label:'标签', options: [
      {key:'group',label:'索引',default:'a',values:[
        ...'abcdefghijklmnopqrstuvwxyz'.split('').map(value=>({value,label:value.toUpperCase()})), {value:'0-9',label:'0–9'}]},
      {key:'range',label:'范围',default:'1',dynamic:true,dependsOn:['group'],values:[]},
      {key:'tag',label:'标签',default:'',dynamic:true,dependsOn:['group','range'],values:[]},
      {key:'sort',label:'排序',default:'post_date',values:[
        {value:'post_date',label:'最新'}, {value:'video_viewed',label:'最多观看'}, {value:'rating',label:'评分最高'}]}]},
  ],
  searchFilters: [{key:'match',label:'匹配方式',default:'all',values:[
    {value:'all',label:'标题与作者匹配'}, {value:'site',label:'原站相关结果'}]}],
  searchHint: '搜索视频或创作者',
  BASE: 'https://pimpbunny.com',
  validId(value) {
    const id = String(value || '');
    if (!/^[A-Za-z0-9][A-Za-z0-9-]{0,179}$/.test(id)) throw Park.error('NOT_FOUND', '作品编号无效');
    return id;
  },
  siteUrl(value, base) {
    return Park.url.site(this, value, base || this.BASE + '/zh/');
  },
  pageUrl(value) {
    const url = this.siteUrl(value);
    if (!url || url.pathname.startsWith('/zh/') === false) throw Park.error('CONFIG', '视频列表地址无效');
    return url.href;
  },
  async getPage(value) {
    const url = this.pageUrl(value);
    // Reuse a recently opened page for detail and playback, and coalesce
    // simultaneous requests to the same browser document.
    const cache = this._pageCache || (this._pageCache = new Map());
    const pending = this._pagePending || (this._pagePending = new Map());
    const saved = cache.get(url);
    if (saved && Date.now() - saved.at < 15000) return saved.page;
    if (pending.has(url)) return pending.get(url);
    const request = this.loadPage(url).then(page => {
      cache.delete(url);
      cache.set(url, {at:Date.now(), page});
      while (cache.size > 4) cache.delete(cache.keys().next().value);
      return page;
    }).finally(() => pending.delete(url));
    pending.set(url, request);
    return request;
  },
  async loadPage(url) {
    const response = await this.http.get(url, {timeout: 30000});
    if (response.status === 404) throw Park.error('NOT_FOUND', '页面不存在');
    if (!response.ok) throw Park.error('HTTP', 'PimpBunny 请求失败', {status: response.status, url: response.url || url});
    const finalUrl = Park.url.response(this, response, url);
    if (response.body.length > 4 * 1024 * 1024) throw Park.error('PARSE', 'PimpBunny 页面解析失败');
    const doc = Park.html.parse(response.body);
    const canonical = doc.querySelector('link[rel="canonical"]')?.getAttribute('href');
    if (canonical && this.siteUrl(canonical, finalUrl)?.pathname === '/zh/404/')
      throw Park.error('NOT_FOUND', '页面不存在');
    return {doc, html: response.body, url: finalUrl.href};
  },
  videoIdFromUrl(value, base) {
    const url = this.siteUrl(value, base);
    const match = url && /^\/zh\/videos\/([A-Za-z0-9][A-Za-z0-9-]{0,179})\/?$/.exec(url.pathname);
    return match ? match[1] : '';
  },
  cardTitle(anchor) {
    const raw = String(anchor.getAttribute('title') || anchor.getAttribute('aria-label') || Park.html.text(anchor) || '').replace(/\s+/g, ' ').trim();
    if (!raw) return '';
    const duration = /(?:^|\s)((?:\d{1,2}:)?\d{1,2}:\d{2})(?:\s|$)/.exec(raw);
    if (!duration) return raw;
    const before = raw.slice(0, duration.index).trim();
    const after = raw.slice(duration.index + duration[0].length).trim();
    if (before && after && before === after) return before;
    return before || after || raw;
  },
  isPaginationAnchor(anchor) {
    const rel = String(anchor.getAttribute('rel') || '').trim().toLowerCase();
    if (rel === 'next' || rel === 'prev' || rel === 'previous') return true;
    const labels = ['aria-label', 'title'].map(name => String(anchor.getAttribute(name) || '').trim());
    labels.push(String(Park.html.text(anchor) || '').replace(/\s+/g, ' ').trim());
    return labels.some(label => /^(?:go to page\s+\d+|(?:next|previous|prev|first|last) page|page\s+\d+)$/i.test(label) ||
      /^(?:首页|末页|上一页|下一页|第\s*\d+\s*页)$/.test(label));
  },
  cardImage(anchor) {
    const candidates = [];
    let current = anchor;
    for (let depth = 0; current && depth < 5; depth++, current = current.parentElement) {
      if (current.querySelectorAll) {
        const videoLinks = [...current.querySelectorAll('a[href*="/zh/videos/"]')].filter(link => this.videoIdFromUrl(link.getAttribute('href')));
        if (depth && videoLinks.length > 1) break;
        const image = current.querySelector('img[data-src], img[data-original], img[src]');
        const raw = image && (image.getAttribute('data-src') || image.getAttribute('data-original') || image.getAttribute('src'));
        const url = raw && this.siteUrl(raw, this.BASE + '/zh/');
        if (url && (url.hostname === 'pimpbunny.com' || url.hostname.endsWith('.pimpbunny.com'))) candidates.push(url.href);
      }
      if (candidates.length) return candidates[0];
    }
    return '';
  },
  cardAuthors(anchor, id) {
    let current = anchor;
    for (let depth = 0; current && depth < 6; depth++, current = current.parentElement) {
      const links = [...current.querySelectorAll('a[href*="/zh/models/"], a[href*="/zh/onlyfans-creators/"]')];
      const ids = new Set([...current.querySelectorAll('a[href*="/zh/videos/"]')].map(a => this.videoIdFromUrl(a.getAttribute('href'))).filter(Boolean));
      if (ids.size > 1 || (ids.size && !ids.has(id))) break;
      const names = links.filter(a => /^\/zh\/(?:models|onlyfans-creators)\/[A-Za-z0-9_-]+\/?$/.test(this.siteUrl(a.getAttribute('href'))?.pathname || ''))
        .map(a => Park.html.text(a).trim()).filter(Boolean);
      if (names.length) return [...new Set(names)];
    }
    return [];
  },
  cards(root) {
    const rows = [], seen = new Set();
    for (const anchor of root.querySelectorAll('a[href*="/zh/videos/"]')) {
      // Pagination links also use /zh/videos/<number>/ on some site pages;
      // they are navigation controls, not video entries.
      if (this.isPaginationAnchor(anchor)) continue;
      const href = anchor.getAttribute('href') || '', id = this.videoIdFromUrl(href, this.BASE + '/zh/');
      if (!id || seen.has(id)) continue;
      const title = this.cardTitle(anchor);
      if (!title) continue;
      const duration = /(?:^|\s)((?:\d{1,2}:)?\d{1,2}:\d{2})(?:\s|$)/.exec(String(anchor.getAttribute('title') || anchor.getAttribute('aria-label') || Park.html.text(anchor)));
      const cover = this.cardImage(anchor);
      const item = {id, title, url: this.BASE + '/zh/videos/' + id + '/', coverAspect: 16 / 9};
      const authors = this.cardAuthors(anchor, id);
      if (authors.length) {
        item.authors = authors;
        const known = this._knownAuthors || (this._knownAuthors = new Map());
        known.delete(id); known.set(id, authors);
        while (known.size > 400) known.delete(known.keys().next().value);
      }
      if (duration) item.duration = duration[1];
      if (cover) item.cover = cover;
      seen.add(id);
      rows.push(item);
      if (rows.length >= 120) break;
    }
    return rows;
  },
  paginationPageNumber(anchor) {
    const labels = ['aria-label', 'title'].map(name => String(anchor.getAttribute(name) || '').trim());
    labels.push(String(Park.html.text(anchor) || '').replace(/\s+/g, ' ').trim());
    for (const label of labels) {
      const match = /^(?:go to page|page)\s*(\d+)$/i.exec(label) || /^第\s*(\d+)\s*页$/.exec(label);
      if (match) return Number(match[1]);
    }
    return null;
  },
  sectionCards(doc, kind) {
    const matches = [...doc.querySelectorAll('h1, h2, h3')].filter(heading => {
      const text = Park.html.text(heading).replace(/\s+/g, ' ').trim();
      if (kind === 'featured') return text === '精选视频';
      if (kind === 'search') return /^视频搜索/.test(text);
      return text === '视频';
    });
    for (const heading of matches) {
      // Current layouts place the corresponding video grid immediately after
      // its heading. Other grids on the same page are unrelated.
      const sibling = heading.nextElementSibling;
      if (sibling) {
        const rows = this.cards(sibling);
        if (rows.length || kind !== 'latest') return rows;
      }
      let current = heading;
      for (let depth = 0; current && depth < 6; depth++, current = current.parentElement) {
        const rows = this.cards(current);
        if (rows.length) return rows;
      }
    }
    return this.cards(doc);
  },
  collectionPath(value) {
    const path = String(value || '');
    return /^\/zh\/(?:tags|categories)\/[A-Za-z0-9][A-Za-z0-9_-]*\/$/.test(path) ? path : '';
  },
  durationText(value) {
    if (!/^\d+$/.test(String(value || ''))) return '';
    const seconds = Number(value);
    if (!Number.isSafeInteger(seconds) || seconds <= 0) return '';
    const hours = Math.floor(seconds / 3600), minutes = Math.floor(seconds / 60) % 60;
    return (hours ? hours + ':' + String(minutes).padStart(2, '0') : String(minutes).padStart(2, '0')) +
      ':' + String(seconds % 60).padStart(2, '0');
  },
  async directory(type, group = '') {
    if (!['categories','tags'].includes(type) || (type === 'tags' && !/^(?:[a-z]|0-9)$/.test(group)))
      throw Park.error('CONFIG', '筛选参数无效');
    const cacheKey = 'directory:' + type + ':' + group, saved = this.store.get(cacheKey);
    if (saved && Date.now() - saved.at < 30 * 60 * 1000 && Array.isArray(saved.items)) return saved.items;
    const {doc} = await this.getPage(this.BASE + '/zh/' + type + '/');
    const pattern = new RegExp('^/zh/' + type + '/([A-Za-z0-9][A-Za-z0-9_-]*)/$');
    const found = new Map();
    for (const link of doc.querySelectorAll('a[href]')) {
      if (link.closest('[class*="_tabs_"], nav, header, footer')) continue;
      const match = pattern.exec(link.getAttribute('href') || ''), label = Park.html.text(link).trim();
      if (!match || !label || label.length > 256) continue;
      const value = match[1], first = value[0].toLowerCase();
      if (type === 'tags' && (group === '0-9' ? !/\d/.test(first) : first !== group)) continue;
      if (!found.has(value)) found.set(value, {value, label});
    }
    if (!found.size) throw Park.error('PARSE', 'PimpBunny 页面解析失败');
    const items = [...found.values()].sort((a,b) => a.value.localeCompare(b.value));
    this.store.set(cacheKey, {at:Date.now(), items});
    return items;
  },
  async filterOptions(req) {
    if (req.scope !== 'feed') return [];
    if (req.feed === 'categories' && req.filter === 'category')
      return [{value:'',label:'全部'}, ...await this.directory('categories')];
    if (req.feed !== 'tags') return [];
    const group = String(req.values?.group || 'a');
    if (req.filter === 'range') {
      const items = await this.directory('tags', group);
      return Array.from({length:Math.ceil(items.length / 250)}, (_,i) => ({
        value:String(i+1), label:(i*250+1) + '–' + Math.min((i+1)*250, items.length)}));
    }
    if (req.filter === 'tag') {
      const range = Number(req.values?.range || 1);
      if (!Number.isSafeInteger(range) || range < 1) throw Park.error('CONFIG', '筛选参数无效');
      return (await this.directory('tags', group)).slice((range-1)*250, range*250);
    }
    return [];
  },
  sortValue(value) {
    const sort = String(value || 'post_date');
    if (!['post_date','video_viewed','rating'].includes(sort)) throw Park.error('CONFIG', '筛选参数无效');
    return sort;
  },
  matchesWords(item, keyword) {
    const normalize = s => String(s || '').normalize('NFKC').toLowerCase();
    const words = normalize(keyword).split(/[\s-]+/).filter(Boolean);
    const fields = [item.id, item.title, ...(item.authors || [])].map(normalize);
    return words.every(word => fields.some(field => /^[a-z0-9]+$/.test(word)
      ? field.split(/[^a-z0-9]+/).some(part => part.startsWith(word))
      : field.includes(word)));
  },
  async listing(url, req = {}, kind) {
    const page = Math.max(1, Math.floor(Number(req.page) || 1));
    const target = this.pageUrl(req.cursor || url);
    const {doc, html, url: finalUrl} = await this.getPage(target);
    const items = this.sectionCards(doc, kind);
    if (!items.length) {
      if (kind === 'search' && [...doc.querySelectorAll('h1, h2, h3')].some(h => /^视频搜索/.test(Park.html.text(h))))
        return {items: [], page, hasNext: false};
      if (/我已年满18周岁|仅限成年人访问|已年满18周岁/.test(html)) {
        throw Park.error('CONFIRM_REQUIRED', '站点年龄确认未自动完成，请重试', {url: finalUrl});
      }
      throw Park.error('PARSE', 'PimpBunny 页面解析失败');
    }
    let cursor;
    const expectedPage = page + 1;
    let collectionBase = new URL(url).pathname.replace(/\/+$/, '');
    if (page > 1 && collectionBase.endsWith('/' + page)) collectionBase = collectionBase.slice(0, -(String(page).length + 1));
    const pagination = doc.querySelectorAll('a[aria-label="Next page"], a[aria-label^="Go to page"], a[rel="next"]');
    for (const anchor of pagination.length ? pagination : doc.querySelectorAll('a[href]')) {
      const href = anchor.getAttribute('href') || '';
      // The site sometimes emits spaces in search links. Normalize before validating.
      let absolute;
      try { absolute = new URL(href, finalUrl).href; } catch { continue; }
      const next = this.siteUrl(absolute, finalUrl);
      if (!next) continue;
      const labeledPage = this.paginationPageNumber(anchor);
      if (kind === 'search') {
        const nextPage = Number(next.searchParams.get('videos_page'));
        const searchPath = new URL(url).pathname;
        if ((nextPage === expectedPage || labeledPage === expectedPage) && next.pathname === searchPath) {cursor = next.href; break;}
      } else if (kind === 'collection') {
        if (next.pathname.replace(/\/+$/, '') === collectionBase + '/' + expectedPage ||
            (labeledPage === expectedPage && next.pathname.startsWith(collectionBase + '/'))) {cursor = next.href; break;}
      } else {
        const expectedPath = kind === 'featured'
          ? (expectedPage === 1 ? '/zh/' : '/zh/' + expectedPage + '/')
          : '/zh/videos/' + (expectedPage === 1 ? '' : expectedPage + '/');
        const sameFeedPath = kind === 'featured'
          ? next.pathname === expectedPath
          : next.pathname.startsWith('/zh/videos/');
        if (next.pathname === expectedPath || (labeledPage === expectedPage && sameFeedPath)) {cursor = next.href; break;}
      }
    }
    if (cursor) {
      const sort = new URL(url).searchParams.get('sort_by'), next = new URL(cursor);
      if (sort && !next.searchParams.has('sort_by')) { next.searchParams.set('sort_by', sort); cursor = next.href; }
    }
    return {items, page, hasNext: !!cursor, cursor};
  },
  async feed(key, req = {}) {
    if (key === 'featured') {
      const page = Math.max(1, Math.floor(Number(req.page) || 1));
      const url = page === 1 ? this.BASE + '/zh/' : this.BASE + '/zh/' + page + '/';
      return this.listing(url, req, 'featured');
    }
    if (key === 'latest') {
      const page = Math.max(1, Math.floor(Number(req.page) || 1));
      const sort = this.sortValue(req.options?.sort);
      const url = this.BASE + '/zh/videos/' + (page === 1 ? '' : page + '/') + '?sort_by=' + sort;
      return this.listing(url, req, 'latest');
    }
    if (key === 'categories' || key === 'tags') {
      const options = req.options || {}, sort = this.sortValue(options.sort);
      let path = '';
      if (key === 'categories') {
        const category = String(options.category || '');
        if (!category) return {items:[],page:1,hasNext:false};
        if (!(await this.directory('categories')).some(x => x.value === category))
          throw Park.error('CONFIG', '筛选参数无效');
        path = '/zh/categories/' + category + '/';
      } else {
        const tag = String(options.tag || ''), group = String(options.group || 'a');
        if (!tag) return {items:[],page:1,hasNext:false};
        const range = Number(options.range || 1), entries = await this.directory('tags', group);
        if (!Number.isSafeInteger(range) || range < 1 ||
            !entries.slice((range-1)*250, range*250).some(x => x.value === tag))
          throw Park.error('CONFIG', '筛选参数无效');
        path = '/zh/tags/' + tag + '/';
      }
      const page = Math.max(1, Math.floor(Number(req.page) || 1));
      const url = this.BASE + path + (page > 1 ? page + '/' : '') + '?sort_by=' + sort;
      return this.listing(url, req, 'collection');
    }
    throw Park.error('CONFIG', '未知视频列表');
  },
  async search(req = {}) {
    const keyword = String(req.keyword || '').trim().replace(/\s+/g, ' ');
    const collection = this.collectionPath(req.filters?.category);
    if (!keyword && collection) {
      const page = Math.max(1, Math.floor(Number(req.page) || 1));
      const base = this.BASE + collection;
      // Keep the collection URL as the base for next-page detection.
      return this.listing(base, {...req, cursor: req.cursor || (page > 1 ? base + page + '/' : undefined)}, 'collection');
    }
    if (!keyword) return {items: [], page: 1, hasNext: false};
    const page = Math.max(1, Math.floor(Number(req.page) || 1));
    const match = String(req.filters?.match || 'all');
    if (!['all','site'].includes(match)) throw Park.error('CONFIG', '筛选参数无效');
    const slug = encodeURIComponent(keyword.toLowerCase());
    const pageUrl = this.BASE + '/zh/search/' + slug + '/' + (page > 1 ? '?videos_page=' + page : '');
    const result = await this.listing(pageUrl, req, 'search');
    if (match === 'all') result.items = result.items.filter(item => this.matchesWords(item, keyword));
    return result;
  },
  async detail(value, preview) {
    const id = this.validId(value), url = this.BASE + '/zh/videos/' + id + '/';
    const {doc, url: finalUrl} = await this.getPage(url);
    const heading = doc.querySelector('#video-title, h1, [class*="heading-h1"]');
    const title = Park.html.text(heading) ||
      doc.querySelector('meta[property="og:title"]')?.getAttribute('content')?.replace(/\s*[|·-]\s*PimpBunny\s*$/i, '').trim();
    if (!title) throw Park.error('PARSE', 'PimpBunny 页面解析失败');
    // The detail panel contains the video's own credits and tags. Navigation and
    // recommendations elsewhere on the page contain unrelated links.
    let panel = heading, detailPanel = null, fallbackPanel = null;
    for (let depth = 0; panel && depth < 6; depth++, panel = panel.parentElement) {
      const hasCreator = !!panel.querySelector('a[href*="/zh/models/"], a[href*="/zh/onlyfans-creators/"]');
      const hasUploader = !!panel.querySelector('[class*="_uploader_"] a[href], .uploader a[href]');
      const hasTaxonomy = !!panel.querySelector('a[href*="/zh/tags/"], a[href*="/zh/categories/"]');
      if (hasCreator || hasUploader || hasTaxonomy) fallbackPanel = panel;
      if (hasTaxonomy && (hasCreator || hasUploader)) {
        detailPanel = panel;
        break;
      }
    }
    detailPanel ||= fallbackPanel;
    const root = detailPanel || doc.querySelector('main, .video-info') || heading?.parentElement || doc;
    const coverValue = doc.querySelector('meta[property="og:image"]')?.getAttribute('content') || '';
    const cover = this.siteUrl(coverValue, finalUrl)?.href || '';
    const meta = property => doc.querySelector('meta[property="' + property + '"]')?.getAttribute('content') || '';
    const uploaded = /^\d{4}-\d{2}-\d{2}/.exec(meta('video:release_date'))?.[0] || '';
    const duration = this.durationText(meta('video:duration'));
    const uploaderLink = [...root.querySelectorAll('[class*="_uploader_"] a[href], .uploader a[href]')]
      .find(a => /^\/zh\/members\/[^/]+\/?$/.test(this.siteUrl(a.getAttribute('href'), finalUrl)?.pathname || ''));
    const uploader = Park.html.text(uploaderLink);
    const views = Park.utils.parseCount(Park.html.text(root.querySelector('[class*="_views_"], .views')));
    const groups = new Map();
    for (const anchor of root.querySelectorAll('a[href]')) {
      const target = this.siteUrl(anchor.getAttribute('href'), finalUrl), name = Park.html.text(anchor);
      if (!target || !name) continue;
      const path = this.collectionPath(target.pathname);
      if (!path) continue;
      let key = '';
      if (path.startsWith('/zh/tags/')) key = 'tag';
      else if (path.startsWith('/zh/categories/')) key = 'category';
      if (!key) continue;
      if (!groups.has(key)) groups.set(key, []);
      if (!groups.get(key).some(item => item.filters.category === path))
        groups.get(key).push({name, keyword: '', filters: {category: path}});
    }
    const tags = [...groups].map(([namespace, values]) => ({namespace, label: namespace === 'category' ? '分类' : '标签', tags: values}));
    // Direct links, restored history and search results may open details without
    // carrying the list-card preview. Recover model/creator links from the
    // detail panel so the credit row does not depend on an earlier list visit.
    const detailAuthors = [...(detailPanel || root).querySelectorAll('a[href]')]
      .filter(anchor => /^\/zh\/(?:models|onlyfans-creators)\/[A-Za-z0-9_-]+\/?$/.test(
        this.siteUrl(anchor.getAttribute('href'), finalUrl)?.pathname || ''))
      .map(anchor => Park.html.text(anchor).trim())
      .filter(Boolean);
    const previewAuthors = preview?.id === id && Array.isArray(preview.authors)
      ? preview.authors.filter(x => typeof x === 'string' && x.trim()) : [];
    const authors = [...new Set([
      ...previewAuthors,
      ...(this._knownAuthors?.get(id) || []),
      ...detailAuthors,
    ])];
    if (authors.length) {
      const known = this._knownAuthors || (this._knownAuthors = new Map());
      known.delete(id); known.set(id, authors);
      while (known.size > 400) known.delete(known.keys().next().value);
    }
    return {id, title, url: finalUrl, cover, coverAspect: 16 / 9, authors,
      ...(uploader ? {uploader} : {}), ...(uploaded ? {uploaded} : {}), ...(duration ? {duration} : {}),
      ...(views ? {views} : {}), description: Park.html.text(doc.querySelector('meta[name="description"]')?.getAttribute('content')), tags};
  },
  async webVideo(value) {
    return {url: this.BASE + '/zh/videos/' + this.validId(value) + '/', navigationDomains: ['pimpbunny.com']};
  },
  async videos(value) {
    const id = this.validId(value);
    const {doc, url: referer} = await this.getPage(this.BASE + '/zh/videos/' + id + '/');
    const player = doc.querySelector('video#videoplayer');
    const candidates = [];
    const addCandidate = (value, preferred = false, label = '') => {
      if (typeof value !== 'string' || !value.trim()) return;
      const parsed = this.siteUrl(value.trim(), referer);
      if (!parsed || parsed.protocol !== 'https:' || parsed.hostname !== 'pimpbunny.com' ||
          !/^\/get_video\/[^?#]+\.mp4\/?$/i.test(parsed.pathname)) return;
      candidates.push({url: parsed, preferred, label});
    };
    const astroValue = value => {
      // Astro serializes strings and arrays as [0, value] and [1, value].
      if (Array.isArray(value) && value.length === 2 && (value[0] === 0 || value[0] === 1)) return value[1];
      return value;
    };
    addCandidate(player?.getAttribute('src'));
    addCandidate(player?.getAttribute('data-src'));
    for (const source of player?.querySelectorAll('source[src], source[data-src]') || [])
      addCandidate(source.getAttribute('src') || source.getAttribute('data-src'));
    // PimpBunny renders its player through an Astro island. The server HTML
    // carries its playable addresses in the island's serialized props, before
    // the browser creates the <video> element. Keep the default source marked
    // as preferred and retain the other offered qualities as fallback lines.
    for (const island of doc.querySelectorAll('[props]')) {
      const serialized = island.getAttribute('props');
      if (!serialized || serialized.length > 256 * 1024 || !/(?:initialSource|sources)/.test(serialized)) continue;
      try {
        const props = JSON.parse(serialized), initial = astroValue(props?.initialSource);
        if (typeof initial === 'string') {
          addCandidate(initial, true);
        } else if (Array.isArray(initial)) {
          for (const item of initial) if (typeof item === 'string') addCandidate(item, true);
        }
        const sources = astroValue(props?.sources);
        if (Array.isArray(sources)) for (const encoded of sources) {
          const entry = astroValue(encoded);
          if (!entry || typeof entry !== 'object' || Array.isArray(entry)) continue;
          const src = astroValue(entry.src);
          const label = astroValue(entry.name);
          if (typeof src === 'string') addCandidate(src, false, typeof label === 'string' ? label : '');
        }
      } catch {}
    }
    const unique = new Map();
    for (const candidate of candidates) {
      const existing = unique.get(candidate.url.href);
      if (existing) {
        existing.preferred ||= candidate.preferred;
        if (!existing.label && candidate.label) existing.label = candidate.label;
      } else unique.set(candidate.url.href, {...candidate});
    }
    if (!unique.size) {
      throw Park.error('UNSUPPORTED', '此视频暂无可用下载地址');
    }
    // 只使用原站播放器当次公开提供的地址，保留站点签发的查询参数。
    return [...unique.values()].map(({url, preferred, label}) => {
      const quality = Number(/(?:_|\/)(\d{3,4})p(?:_|\.mp4)/i.exec(url.pathname)?.[1]) ||
        Number(/\b(\d{3,4})p\b/i.exec(label)?.[1]) || 0;
      return {url: url.href, format: 'mp4', quality, label: label || (quality ? quality + 'P' : '原站线路'),
        preferred, headers: {Referer: referer}};
    }).sort((a, b) => b.quality - a.quality);
  },
});
