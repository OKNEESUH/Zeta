(() => {
const archiveFeeds = {chinese: '/中文音声', japanese: '/日韩音声', english: '/English', all: '/'};
const archive = Park.createVoiceArchive({base: 'https://asmrmoon.com', feeds: archiveFeeds, languageRoots: {'/中文音声': 'chineseSpoken'}});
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
    'zh-Hant': {'中文、日韩与英语音声归档，支持多层目录与搜索': '中文、日韓與英語音聲歸檔，支援多層目錄與搜尋', '日韩音声': '日韓音聲'},
    ja: {'中文、日韩与英语音声归档，支持多层目录与搜索': '中国語・日韓・英語音声のアーカイブ。階層表示と検索に対応', '日韩音声': '日本語・韓国語音声'},
    ko: {'中文、日韩与英语音声归档，支持多层目录与搜索': '중국어·일본어·한국어·영어 음성 보관함. 폴더와 검색 지원', '日韩音声': '일본어·한국어 음성'},
    en: {'中文、日韩与英语音声归档，支持多层目录与搜索': 'Chinese, Japanese, Korean and English voice archive with folders and search', '日韩音声': 'Japanese and Korean'},
    es: {'中文、日韩与英语音声归档，支持多层目录与搜索': 'Archivo de audios chinos, japoneses, coreanos e ingleses con carpetas y búsqueda', '日韩音声': 'Japonés y coreano'},
    ru: {'中文、日韩与英语音声归档，支持多层目录与搜索': 'Архив китайских, японских, корейских и английских аудио с папками и поиском', '日韩音声': 'Японский и корейский'},
    ar: {'中文、日韩与英语音声归档，支持多层目录与搜索': 'أرشيف صوتيات صينية ويابانية وكورية وإنجليزية مع مجلدات وبحث', '日韩音声': 'اليابانية والكورية'},
  },
  key: 'asmrmoon', name: 'ASMR Moon', version: '0.0.5', minAppVersion: '0.13.3',
  type: 'voice', category: 'asmr', color: '#665D89',
  description: '中文、日韩与英语音声归档，支持多层目录与搜索',
  homepage: 'https://asmrmoon.com', domains: ['asmrmoon.com'],
  network: {vpnHint: true},
  media: {mode: 'native', scope: 'session', origin: 'https://asmrmoon.com'},
  defaultFeed: 'chinese',
  feeds: [{key: 'chinese', label: '中文'}, {key: 'japanese', label: '日韩音声'}, {key: 'english', label: '英语'}, {key: 'all', label: '根目录'}],
  searchFilters: [
    {key: 'section', label: '分类', default: 'all', values: [{value: 'all', label: '全部'},
      {value: 'chinese', label: '中文'}, {value: 'japanese', label: '日韩音声'}, {value: 'english', label: '英语'}]},
    {key: 'scope', label: '类型', default: 'directory', values: [{value: 'all', label: '全部'},
      {value: 'directory', label: '目录'}, {value: 'file', label: '文件'}]},
  ],
});
})();
