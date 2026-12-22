Park.register({
  i18n: {
    'zh-Hant': {'公开直播间':'公開直播間','女性':'女性','男性':'男性','情侣':'情侶','跨性别':'跨性別','全部':'全部','未知直播列表':'未知直播列表','直播请求失败':'直播請求失敗','直播数据无效':'直播資料無效','直播间不存在':'直播間不存在','直播间暂不可用':'直播間暫不可用','直播间编号无效':'直播間編號無效'},
    en: {'公开直播间':'Public live rooms','女性':'Female','男性':'Male','情侣':'Couples','跨性别':'Trans','全部':'All','未知直播列表':'Unknown live feed','直播请求失败':'Live request failed','直播数据无效':'Invalid live data','直播间不存在':'Live room not found','直播间暂不可用':'Live room is currently unavailable','直播间编号无效':'Invalid live room ID'},
    ja: {'公开直播间':'公開ライブ配信','女性':'女性','男性':'男性','情侣':'カップル','跨性别':'トランス','全部':'すべて','未知直播列表':'不明なライブ一覧','直播请求失败':'ライブ配信の取得に失敗しました','直播数据无效':'ライブデータが無効です','直播间不存在':'ライブ配信が見つかりません','直播间暂不可用':'ライブ配信は現在利用できません','直播间编号无效':'無効なライブ ID'},
    ko: {'公开直播间':'공개 라이브 방송','女性':'여성','男性':'남성','情侣':'커플','跨性别':'트랜스','全部':'전체','未知直播列表':'알 수 없는 라이브 목록','直播请求失败':'라이브 요청 실패','直播数据无效':'잘못된 라이브 데이터','直播间不存在':'라이브 방송을 찾을 수 없습니다','直播间暂不可用':'현재 라이브 방송을 사용할 수 없습니다','直播间编号无效':'잘못된 라이브 ID'},
    es: {'公开直播间':'Salas públicas en directo','女性':'Mujeres','男性':'Hombres','情侣':'Parejas','跨性别':'Trans','全部':'Todos','未知直播列表':'Lista de directos desconocida','直播请求失败':'Error al solicitar el directo','直播数据无效':'Datos de directo no válidos','直播间不存在':'Sala de directo no encontrada','直播间暂不可用':'El directo no está disponible','直播间编号无效':'ID de directo no válido'},
    ru: {'公开直播间':'Открытые эфиры','女性':'Женщины','男性':'Мужчины','情侣':'Пары','跨性别':'Транс','全部':'Все','未知直播列表':'Неизвестная лента эфиров','直播请求失败':'Ошибка запроса эфира','直播数据无效':'Некорректные данные эфира','直播间不存在':'Эфир не найден','直播间暂不可用':'Эфир сейчас недоступен','直播间编号无效':'Неверный ID эфира'},
    ar: {'公开直播间':'غرف بث عامة','女性':'نساء','男性':'رجال','情侣':'أزواج','跨性别':'عابرون جندرياً','全部':'الكل','未知直播列表':'قائمة بث غير معروفة','直播请求失败':'فشل طلب البث','直播数据无效':'بيانات بث غير صالحة','直播间不存在':'غرفة البث غير موجودة','直播间暂不可用':'البث غير متاح حالياً','直播间编号无效':'معرّف بث غير صالح'},
  },
  key: 'chaturbate', name: 'Chaturbate', version: '0.0.1', minAppVersion: '0.13.6',
  type: 'video', category: 'live', language: 'en', color: '#ff8b22',
  description: '公开直播间', homepage: 'https://chaturbate.com/female-cams/',
  domains: ['chaturbate.com'],
  network: {mode: 'native', origin: 'https://chaturbate.com', vpnHint: true},
  media: {mode: 'native', scope: 'session', origin: 'https://chaturbate.com'},
  imageNetwork: {mode: 'browser', origin: 'https://chaturbate.com', domains: ['mmcdn.com']},
  imageHeaders: {Referer: 'https://chaturbate.com/'},
  idPattern: '^[A-Za-z0-9_]{2,80}$',
  linkPatterns: ['chaturbate\\.com/([A-Za-z0-9_]{2,80})/(?:\\?.*)?$'],
  defaultFeed: 'female',
  feeds: [{key:'female',label:'女性'}, {key:'male',label:'男性'}, {key:'couple',label:'情侣'},
    {key:'trans',label:'跨性别'}, {key:'all',label:'全部'}],
  BASE: 'https://chaturbate.com',
  validId(value) {
    const id = String(value || '');
    if (!/^[A-Za-z0-9_]{2,80}$/.test(id)) throw Park.error('NOT_FOUND', '直播间编号无效');
    return id;
  },
  validTag(value) {
    const tag = String(value || '').replace(/^#/, '');
    return /^[A-Za-z0-9_]{1,80}$/.test(tag) ? tag : '';
  },
  item(row) {
    const id = String(row?.username || '');
    if (!/^[A-Za-z0-9_]{2,80}$/.test(id) || row.current_show !== 'public' || row.has_password || row.source_name === 'pr') return null;
    const cover = Park.url.parse(String(row.img || ''), this.BASE, ['mmcdn.com'])?.href || '';
    return {id, title: id, cover, coverAspect: 16 / 9, url: this.BASE + '/' + id + '/',
      mediaKind: 'video', authors: [id], views: Math.max(0, Number(row.num_users) || 0),
      subtitle: String(row.room_subject || row.subject || '').slice(0, 300), chapters: null};
  },
  async list({gender = '', keyword = '', tag = '', page = 1} = {}) {
    const limit = 30, offset = (page - 1) * limit;
    let url = this.BASE + '/api/ts/roomlist/room-list/?show=public&limit=' + limit + '&offset=' + offset;
    if (gender) url += '&genders=' + encodeURIComponent(gender);
    if (keyword) url += '&keywords=' + encodeURIComponent(keyword);
    if (tag) url += '&hashtags=' + encodeURIComponent(tag);
    const r = await this.http.get(url, {headers: {Referer: this.BASE + '/female-cams/'}, timeout: 30000});
    if (!r.ok) throw Park.error('HTTP', '直播请求失败', {status: r.status});
    let data; try { data = r.json(); } catch (_) { throw Park.error('PARSE', '直播数据无效'); }
    if (!Array.isArray(data?.rooms) || !Number.isFinite(Number(data.total_count))) throw Park.error('PARSE', '直播数据无效');
    const unique = new Map();
    for (const row of data.rooms) {
      const item = this.item(row);
      if (item && !unique.has(item.id.toLowerCase())) unique.set(item.id.toLowerCase(), item);
    }
    return {rows: data.rooms, items: [...unique.values()], page, hasNext: offset + limit < Number(data.total_count)};
  },
  page(req) {
    const page = Number(req?.page || 1);
    if (!Number.isSafeInteger(page) || page < 1 || page > 10000) throw Park.error('CONFIG', '直播数据无效');
    return page;
  },
  async feed(key, req = {}) {
    const genders = {female:'f', male:'m', couple:'c', trans:'t', all:''};
    if (!Object.prototype.hasOwnProperty.call(genders, key)) throw Park.error('CONFIG', '未知直播列表');
    const {items, page, hasNext} = await this.list({gender: genders[key], page: this.page(req)});
    return {items, page, hasNext};
  },
  async search(req = {}) {
    const keyword = String(req.keyword || '').trim().slice(0, 100);
    const tag = this.validTag(req.filters?.tag);
    if (!keyword && !tag) return {items: [], page: 1, hasNext: false};
    const {items, page, hasNext} = await this.list({keyword, tag, page: this.page(req)});
    return {items, page, hasNext};
  },
  async detail(value) {
    const id = this.validId(value);
    for (let page = 1; page <= 5; page++) {
      const data = await this.list({keyword: id, page});
      const row = data.rows.find(x => String(x.username).toLowerCase() === id.toLowerCase());
      if (row) {
        const item = this.item(row);
        if (!item) throw Park.error('UNSUPPORTED', '直播间暂不可用');
        const tags = [...new Set((Array.isArray(row.tags) ? row.tags : []).map(t => this.validTag(t)).filter(Boolean))]
          .map(tag => ({name: tag, keyword: '', filters: {tag}}));
        return {...item, description: String(row.room_subject || row.subject || ''),
          tags: tags.length ? [{namespace:'tag', label:'标签', tags}] : []};
      }
      if (!data.hasNext) break;
    }
    throw Park.error('NOT_FOUND', '直播间不存在');
  },
  async videos(value) {
    const id = this.validId(value), room = this.BASE + '/' + id + '/';
    const page = await this.http.get(room, {timeout: 30000});
    if (!page.ok) throw Park.error('HTTP', '直播请求失败', {status: page.status});
    const cookies = await this.cookies.get(this.BASE + '/');
    const csrf = String(cookies.csrftoken || '');
    if (!/^[A-Za-z0-9]{32,128}$/.test(csrf)) throw Park.error('UNSUPPORTED', '直播间暂不可用');
    const response = await this.http.post(this.BASE + '/get_edge_hls_url_ajax/', {
      body: 'room_slug=' + encodeURIComponent(id) + '&bandwidth=high', timeout: 30000,
      headers: {'Content-Type':'application/x-www-form-urlencoded', 'X-CSRFToken':csrf,
        'X-Requested-With':'XMLHttpRequest', Referer:room, Origin:this.BASE},
    });
    if (!response.ok) throw Park.error('HTTP', '直播请求失败', {status: response.status});
    let data; try { data = response.json(); } catch (_) { throw Park.error('PARSE', '直播数据无效'); }
    const media = Park.url.parse(String(data?.url || ''), this.BASE, ['mmcdn.com']);
    if (data?.success !== true || data.room_status !== 'public' || !media) throw Park.error('UNSUPPORTED', '直播间暂不可用');
    return [{url: media.href, format:'hls', label:'直播', preferred:true, headers:{Referer:room}}];
  },
  async webVideo(value) {
    return {url: this.BASE + '/' + this.validId(value) + '/', navigationDomains: ['chaturbate.com']};
  },
});
