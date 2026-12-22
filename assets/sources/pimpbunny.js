/* PimpBunny：站内列表、搜索与原站播放器提供的媒体。 */
Park.register({
  i18n: {
    "zh-Hant": {
      "此视频暂无可用下载地址": "此影片暫無可用下載位址",
      "PimpBunny 请求失败": "PimpBunny 請求失敗",
      "PimpBunny 页面解析失败": "無法解析 PimpBunny 頁面",
      "综合成人视频，支持推荐、分页、搜索、播放与可用视频下载": "綜合成人影片，支援推薦、分頁、搜尋、播放與可用影片下載",
    },
    ja: {
      "此视频暂无可用下载地址": "この動画には利用可能なダウンロード先がありません",
      "PimpBunny 请求失败": "PimpBunny のリクエストに失敗しました",
      "PimpBunny 页面解析失败": "PimpBunny のページを解析できません",
      "综合成人视频，支持推荐、分页、搜索、播放与可用视频下载": "成人動画のおすすめ、ページ送り、検索、再生、利用可能な動画のダウンロードに対応",
    },
    ko: {
      "此视频暂无可用下载地址": "이 영상에는 사용 가능한 다운로드 주소가 없습니다",
      "PimpBunny 请求失败": "PimpBunny 요청에 실패했습니다",
      "PimpBunny 页面解析失败": "PimpBunny 페이지를 분석하지 못했습니다",
      "综合成人视频，支持推荐、分页、搜索、播放与可用视频下载": "성인 영상 추천, 페이지 이동, 검색, 재생 및 이용 가능한 영상 다운로드 지원",
    },
    en: {
      "此视频暂无可用下载地址": "No download address is available for this video",
      "PimpBunny 请求失败": "PimpBunny request failed",
      "PimpBunny 页面解析失败": "Could not parse the PimpBunny page",
      "综合成人视频，支持推荐、分页、搜索、播放与可用视频下载": "Adult video recommendations, pagination, search, playback and downloads of available videos",
    },
    es: {
      "此视频暂无可用下载地址": "No hay una dirección de descarga disponible para este vídeo",
      "PimpBunny 请求失败": "Error en la solicitud a PimpBunny",
      "PimpBunny 页面解析失败": "No se pudo analizar la página de PimpBunny",
      "综合成人视频，支持推荐、分页、搜索、播放与可用视频下载": "Recomendaciones, paginación, búsqueda, reproducción y descarga de vídeos disponibles para adultos",
    },
    ru: {
      "此视频暂无可用下载地址": "Для этого видео нет доступного адреса загрузки",
      "PimpBunny 请求失败": "Не удалось выполнить запрос к PimpBunny",
      "PimpBunny 页面解析失败": "Не удалось разобрать страницу PimpBunny",
      "综合成人视频，支持推荐、分页、搜索、播放与可用视频下载": "Рекомендации, страницы, поиск, воспроизведение и загрузка доступных видео для взрослых",
    },
    ar: {
      "此视频暂无可用下载地址": "لا يتوفر عنوان تنزيل لهذا الفيديو",
      "PimpBunny 请求失败": "تعذر إرسال الطلب إلى PimpBunny",
      "PimpBunny 页面解析失败": "تعذر تحليل صفحة PimpBunny",
      "综合成人视频，支持推荐、分页、搜索、播放与可用视频下载": "توصيات فيديوهات للبالغين والتنقل بين الصفحات والبحث والتشغيل وتنزيل الفيديوهات المتاحة",
    },
  },
  key: 'pimpbunny', name: 'PimpBunny', version: '0.0.2', minAppVersion: '0.13.6', type: 'video', category: 'adult',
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
    {key: 'latest', label: '最新'},
  ],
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
    const response = await this.http.get(url, {timeout: 30000});
    if (response.status === 404) throw Park.error('NOT_FOUND', '页面不存在');
    if (!response.ok) throw Park.error('HTTP', 'PimpBunny 请求失败', {status: response.status, url: response.url || url});
    const finalUrl = Park.url.response(this, response, url);
    if (response.body.length > 4 * 1024 * 1024) throw Park.error('PARSE', 'PimpBunny 页面解析失败');
    return {doc: Park.html.parse(response.body), html: response.body, url: finalUrl.href};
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
  cardImage(anchor) {
    const candidates = [];
    let current = anchor;
    for (let depth = 0; current && depth < 5; depth++, current = current.parentElement) {
      if (current.querySelectorAll) {
        const videoLinks = [...current.querySelectorAll('a[href]')].filter(link => this.videoIdFromUrl(link.getAttribute('href')));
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
  cards(root) {
    const rows = [], seen = new Set();
    for (const anchor of root.querySelectorAll('a[href]')) {
      const href = anchor.getAttribute('href') || '', id = this.videoIdFromUrl(href, this.BASE + '/zh/');
      if (!id || seen.has(id)) continue;
      const title = this.cardTitle(anchor);
      if (!title) continue;
      const duration = /(?:^|\s)((?:\d{1,2}:)?\d{1,2}:\d{2})(?:\s|$)/.exec(String(anchor.getAttribute('title') || anchor.getAttribute('aria-label') || Park.html.text(anchor)));
      const cover = this.cardImage(anchor);
      const item = {id, title, url: this.BASE + '/zh/videos/' + id + '/', coverAspect: 16 / 9};
      if (duration) item.duration = duration[1];
      if (cover) item.cover = cover;
      seen.add(id);
      rows.push(item);
      if (rows.length >= 120) break;
    }
    return rows;
  },
  sectionCards(doc, kind) {
    const matches = [...doc.querySelectorAll('h1, h2, h3')].filter(heading => {
      const text = Park.html.text(heading).replace(/\s+/g, ' ').trim();
      if (kind === 'featured') return text === '精选视频';
      if (kind === 'search') return /^视频搜索/.test(text);
      return text === '视频';
    });
    for (const heading of matches) {
      let current = heading;
      for (let depth = 0; current && depth < 6; depth++, current = current.parentElement) {
        const rows = this.cards(current);
        if (rows.length) return rows;
      }
    }
    return this.cards(doc);
  },
  async listing(url, req = {}, kind) {
    const page = Math.max(1, Math.floor(Number(req.page) || 1));
    const target = this.pageUrl(req.cursor || url);
    const {doc, html, url: finalUrl} = await this.getPage(target);
    const items = this.sectionCards(doc, kind);
    if (!items.length) {
      if (/我已年满18周岁|仅限成年人访问|已年满18周岁/.test(html)) {
        throw Park.error('CONFIRM_REQUIRED', '站点年龄确认未自动完成，请重试', {url: finalUrl});
      }
      throw Park.error('PARSE', 'PimpBunny 页面解析失败');
    }
    let cursor;
    const current = new URL(finalUrl), expectedPage = page + 1;
    for (const anchor of doc.querySelectorAll('a[href]')) {
      const href = anchor.getAttribute('href') || '', next = this.siteUrl(href, finalUrl);
      if (!next) continue;
      if (kind === 'search') {
        const nextPage = Number(next.searchParams.get('videos_page'));
        if (nextPage === expectedPage && next.pathname.startsWith('/zh/search/')) {cursor = next.href; break;}
      } else {
        const expectedPath = kind === 'featured'
          ? (expectedPage === 1 ? '/zh/' : '/zh/' + expectedPage + '/')
          : '/zh/videos/' + (expectedPage === 1 ? '' : expectedPage + '/');
        if (next.pathname === expectedPath) {cursor = next.href; break;}
      }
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
      const url = this.BASE + '/zh/videos/' + (page === 1 ? '' : page + '/');
      return this.listing(url, req, 'latest');
    }
    throw Park.error('CONFIG', '未知视频列表');
  },
  async search(req = {}) {
    const keyword = String(req.keyword || '').trim().replace(/\s+/g, ' ');
    if (!keyword) return {items: [], page: 1, hasNext: false};
    const page = Math.max(1, Math.floor(Number(req.page) || 1));
    const slug = encodeURIComponent(keyword.toLowerCase().replace(/\s+/g, '-'));
    const pageUrl = page === 1
      ? this.BASE + '/zh/search/' + slug + '/'
      : this.BASE + '/zh/search/' + encodeURIComponent(keyword.toLowerCase()) + '/?videos_page=' + page;
    return this.listing(pageUrl, req, 'search');
  },
  async detail(value) {
    const id = this.validId(value), url = this.BASE + '/zh/videos/' + id + '/';
    const {doc, url: finalUrl} = await this.getPage(url);
    const title = Park.html.text(doc.querySelector('h1')) ||
      doc.querySelector('meta[property="og:title"]')?.getAttribute('content')?.replace(/\s*[|·-]\s*PimpBunny\s*$/i, '').trim();
    if (!title) throw Park.error('PARSE', 'PimpBunny 页面解析失败');
    const coverValue = doc.querySelector('meta[property="og:image"]')?.getAttribute('content') || '';
    const cover = this.siteUrl(coverValue, finalUrl)?.href || '';
    const groups = new Map();
    for (const anchor of doc.querySelectorAll('a[href]')) {
      const target = this.siteUrl(anchor.getAttribute('href'), finalUrl), name = Park.html.text(anchor);
      if (!target || !name) continue;
      let key = '';
      if (/^\/zh\/tags\//.test(target.pathname)) key = 'tag';
      else if (/^\/zh\/categories\//.test(target.pathname)) key = 'category';
      if (!key) continue;
      if (!groups.has(key)) groups.set(key, []);
      if (!groups.get(key).some(item => item.name === name)) groups.get(key).push({name, keyword: name});
    }
    const tags = [...groups].map(([namespace, values]) => ({namespace, label: namespace === 'category' ? '分类' : '标签', tags: values}));
    return {id, title, url: finalUrl, cover, coverAspect: 16 / 9, description: Park.html.text(doc.querySelector('meta[name="description"]')?.getAttribute('content')), tags};
  },
  async webVideo(value) {
    return {url: this.BASE + '/zh/videos/' + this.validId(value) + '/', navigationDomains: ['pimpbunny.com']};
  },
  async videos(value) {
    const id = this.validId(value);
    const {doc, url: referer} = await this.getPage(this.BASE + '/zh/videos/' + id + '/');
    const player = doc.querySelector('video#videoplayer');
    const raw = player?.getAttribute('src') || player?.querySelector('source[src]')?.getAttribute('src');
    const url = raw && this.siteUrl(raw, referer);
    if (!url || url.hostname !== 'pimpbunny.com' || !/^\/get_video\/[^?#]+\.mp4\/?$/i.test(url.pathname)) {
      throw Park.error('UNSUPPORTED', '此视频暂无可用下载地址');
    }
    // 仅使用原站播放器当次公开提供的地址，保留站点签发的查询参数。
    const quality = Number(/_(\d{3,4})p\.mp4/i.exec(url.pathname)?.[1]) || 0;
    return [{url: url.href, format: 'mp4', quality, label: quality ? quality + 'P' : '原画',
      preferred: true, headers: {Referer: referer}}];
  },
});
