(() => {
const archiveFeeds = {chinese: '/asmr/中文音声', translated: '/asmr/橙澄子汉化组', english: '/asmr/英语音声', all: '/'};
const archive = Park.createVoiceArchive({base: 'https://www.asmrgay.com', feeds: archiveFeeds, languageRoots: {'/asmr/中文音声': 'chineseSpoken'}, subtitleRoots: {'/asmr/橙澄子汉化组': 'zh'}});
function withAuthor(value) {
  if (!value || typeof value !== 'object') return value;
  const id = String(value.id || ''), roots = Object.values(archiveFeeds).filter(root => root !== '/' && id.startsWith(root + '/')).sort((a, b) => b.length - a.length);
  const root = roots[0];
  if (!root) return value;
  const relative = id.slice(root.length + 1).split('/').filter(Boolean);
  if (!relative.length || value.voiceNodeType !== 'directory' && relative.length < 2) return value;
  const author = relative[0].trim();
  return author ? {...value, authors: [author], uploader: author} : value;
}
function withAuthorsPage(page) { return page && Array.isArray(page.items) ? {...page, items: page.items.map(withAuthor)} : page; }
Park.register({
  ...archive,
  async feed(key, request) { return withAuthorsPage(await archive.feed.call(this, key, request)); },
  async search(request) { return withAuthorsPage(await archive.search.call(this, request)); },
  async detail(id, preview) { return withAuthor(await archive.detail.call(this, id, preview)); },
  async voiceDirectory(id, directory, options) { return withAuthorsPage(await archive.voiceDirectory.call(this, id, directory, options)); },
  i18n: {
    'zh-Hant': {'中文及汉化音声归档，支持多层目录与搜索': '中文及漢化音聲歸檔，支援多層目錄與搜尋', '汉化音声': '漢化音聲'},
    ja: {'中文及汉化音声归档，支持多层目录与搜索': '中国語・中国語訳音声のアーカイブ。階層表示と検索に対応', '汉化音声': '中国語訳音声'},
    ko: {'中文及汉化音声归档，支持多层目录与搜索': '중국어 및 중국어 번역 음성 보관함. 폴더와 검색 지원', '汉化音声': '중국어 번역 음성'},
    en: {'中文及汉化音声归档，支持多层目录与搜索': 'Chinese and translated voice archive with folders and search', '汉化音声': 'Chinese translations'},
    es: {'中文及汉化音声归档，支持多层目录与搜索': 'Archivo de audios chinos y traducidos con carpetas y búsqueda', '汉化音声': 'Traducciones al chino'},
    ru: {'中文及汉化音声归档，支持多层目录与搜索': 'Архив китайских и переведённых аудио с папками и поиском', '汉化音声': 'Переводы на китайский'},
    ar: {'中文及汉化音声归档，支持多层目录与搜索': 'أرشيف صوتيات صينية ومترجمة مع مجلدات وبحث', '汉化音声': 'ترجمات صينية'},
  },
  key: 'asmrgay', name: 'ASMR Gay', version: '0.0.6', minAppVersion: '0.13.3',
  type: 'voice', category: 'asmr', color: '#6A5E82',
  description: '中文及汉化音声归档，支持多层目录与搜索',
  homepage: 'https://www.asmrgay.com', domains: ['asmrgay.com'],
  network: {mode: 'auto', vpnHint: true},
  media: {mode: 'native', scope: 'session', origin: 'https://www.asmrgay.com'},
  defaultFeed: 'chinese',
  feeds: [{key: 'chinese', label: '中文'}, {key: 'translated', label: '汉化音声'}, {key: 'english', label: '英语'}, {key: 'all', label: '根目录'}],
  searchFilters: [
    {key: 'section', label: '分类', default: 'all', values: [{value: 'all', label: '全部'},
      {value: 'chinese', label: '中文'}, {value: 'translated', label: '汉化音声'}, {value: 'english', label: '英语'}]},
    {key: 'scope', label: '类型', default: 'directory', values: [{value: 'all', label: '全部'},
      {value: 'directory', label: '目录'}, {value: 'file', label: '文件'}]},
  ],
});
})();
