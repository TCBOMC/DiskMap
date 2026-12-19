# -*- coding: utf-8 -*-
"""生成 DiskMap 的 Qt .ts 翻译文件；术语优先复用 GameSaveBackup 词典。"""
import json, os, html

HERE = os.path.dirname(os.path.abspath(__file__))
GSB_DICT = r'C:/Users/TRSEIMC/WorkBuddy/2026-12-17-22-13-52/DiskMap/_gsb_dict.json'

LANGS = {
    'zh_CN': '简体中文', 'zh_TW': '繁體中文', 'en_US': 'English',
    'de_DE': 'Deutsch', 'es_ES': 'Español', 'fr_FR': 'Français',
    'ja_JP': '日本語', 'ko_KR': '한국어', 'ru_RU': 'Русский',
}

try:
    gsb = json.load(open(GSB_DICT, encoding='utf-8'))
except Exception:
    gsb = {}

# 每条：中文 key -> {lang: translation}；缺省语言用 key 本身（中文原文）回退。
# 带参数用 {0} {1} 占位符，与 string.Format(Loc.Get(key), args) 配合。
T = {}

def add(key, **kw):
    T[key] = kw

# ---------- 通用（复用 GSB，此处显式给出保证一致）----------
add('跟随系统', zh_CN='跟随系统', zh_TW='跟隨系統', en_US='Follow system', de_DE='Systemsprache', es_ES='Seguir el sistema', fr_FR='Suivre le système', ja_JP='システムに従う', ko_KR='시스템 설정 따르기', ru_RU='Как в системе')
add('设置', zh_CN='设置', zh_TW='設定', en_US='Settings', de_DE='Einstellungen', es_ES='Ajustes', fr_FR='Paramètres', ja_JP='設定', ko_KR='설정', ru_RU='Настройки')
add('界面语言', zh_CN='界面语言', zh_TW='介面語言', en_US='Interface language', de_DE='Sprache der Oberfläche', es_ES='Idioma de la interfaz', fr_FR='Langue de l’interface', ja_JP='表示言語', ko_KR='인터페이스 언어', ru_RU='Язык интерфейса')
add('详情显示方式', zh_CN='详情显示方式', zh_TW='詳細資料顯示方式', en_US='Details display mode', de_DE='Anzeigemodus für Details', es_ES='Modo de visualización de detalles', fr_FR='Mode d’affichage des détails', ja_JP='詳細の表示方法', ko_KR='세부 정보 표시 방식', ru_RU='Способ отображения сведений')
add('悬停时显示详情', zh_CN='悬停时显示详情', zh_TW='暫留時顯示詳細資料', en_US='Show details on hover', de_DE='Details beim Hover anzeigen', es_ES='Mostrar detalles al pasar el cursor', fr_FR='Afficher les détails au survol', ja_JP='ホバー時に詳細を表示', ko_KR='마우스를 올리면 세부 정보 표시', ru_RU='Показывать сведения при наведении')
add('点击时显示详情', zh_CN='点击时显示详情', zh_TW='按一下時顯示詳細資料', en_US='Show details on click', de_DE='Details bei Klick anzeigen', es_ES='Mostrar detalles al hacer clic', fr_FR='Afficher les détails au clic', ja_JP='クリック時に詳細を表示', ko_KR='클릭하면 세부 정보 표시', ru_RU='Показывать сведения по щелчку')
add('显示剩余空间', zh_CN='显示剩余空间', zh_TW='顯示剩餘空間', en_US='Show free space', de_DE='Freien Speicher anzeigen', es_ES='Mostrar espacio libre', fr_FR='Afficher l’espace libre', ja_JP='空き領域を表示', ko_KR='여유 공간 표시', ru_RU='Показывать свободное место')
add('剩余空间', zh_CN='剩余空间', zh_TW='剩餘空間', en_US='Free space', de_DE='Freier Speicher', es_ES='Espacio libre', fr_FR='Espace libre', ja_JP='空き領域', ko_KR='여유 공간', ru_RU='Свободное место')
add('确定', zh_CN='确定', zh_TW='確定', en_US='OK', de_DE='OK', es_ES='Aceptar', fr_FR='OK', ja_JP='OK', ko_KR='확인', ru_RU='ОК')
add('取消', zh_CN='取消', zh_TW='取消', en_US='Cancel', de_DE='Abbrechen', es_ES='Cancelar', fr_FR='Annuler', ja_JP='キャンセル', ko_KR='취소', ru_RU='Отмена')
add('关闭', zh_CN='关闭', zh_TW='關閉', en_US='Close', de_DE='Schließen', es_ES='Cerrar', fr_FR='Fermer', ja_JP='閉じる', ko_KR='닫기', ru_RU='Закрыть')
add('删除', zh_CN='删除', zh_TW='刪除', en_US='Delete', de_DE='Löschen', es_ES='Eliminar', fr_FR='Supprimer', ja_JP='削除', ko_KR='삭제', ru_RU='Удалить')
add('复制', zh_CN='复制', zh_TW='複製', en_US='Copy', de_DE='Kopieren', es_ES='Copiar', fr_FR='Copier', ja_JP='コピー', ko_KR='복사', ru_RU='Копировать')

# ---------- 状态 / 通用标签 ----------
add('就绪', zh_CN='就绪', zh_TW='就緒', en_US='Ready', de_DE='Bereit', es_ES='Listo', fr_FR='Prêt', ja_JP='準備完了', ko_KR='준비됨', ru_RU='Готово')
add('文件夹', zh_CN='文件夹', zh_TW='資料夾', en_US='Folder', de_DE='Ordner', es_ES='Carpeta', fr_FR='Dossier', ja_JP='フォルダー', ko_KR='폴더', ru_RU='Папка')
add('文件', zh_CN='文件', zh_TW='檔案', en_US='File', de_DE='Datei', es_ES='Archivo', fr_FR='Fichier', ja_JP='ファイル', ko_KR='파일', ru_RU='Файл')

# ---------- 文件类型图例 ----------
add('视频', zh_CN='视频', zh_TW='影片', en_US='Video', de_DE='Video', es_ES='Vídeo', fr_FR='Vidéo', ja_JP='動画', ko_KR='비디오', ru_RU='Видео')
add('图片', zh_CN='图片', zh_TW='圖片', en_US='Images', de_DE='Bilder', es_ES='Imágenes', fr_FR='Images', ja_JP='画像', ko_KR='이미지', ru_RU='Изображения')
add('音频', zh_CN='音频', zh_TW='音訊', en_US='Audio', de_DE='Audio', es_ES='Audio', fr_FR='Audio', ja_JP='オーディオ', ko_KR='오디오', ru_RU='Аудио')
add('压缩包', zh_CN='压缩包', zh_TW='壓縮檔', en_US='Archives', de_DE='Archive', es_ES='Archivos comprimidos', fr_FR='Archives', ja_JP='アーカイブ', ko_KR='압축 파일', ru_RU='Архивы')
add('代码', zh_CN='代码', zh_TW='程式碼', en_US='Code', de_DE='Code', es_ES='Código', fr_FR='Code', ja_JP='コード', ko_KR='코드', ru_RU='Код')
add('文档', zh_CN='文档', zh_TW='文件', en_US='Documents', de_DE='Dokumente', es_ES='Documentos', fr_FR='Documents', ja_JP='ドキュメント', ko_KR='문서', ru_RU='Документы')
add('程序', zh_CN='程序', zh_TW='程式', en_US='Programs', de_DE='Programme', es_ES='Programas', fr_FR='Programmes', ja_JP='プログラム', ko_KR='프로그램', ru_RU='Программы')
add('模型/数据', zh_CN='模型/数据', zh_TW='模型/資料', en_US='Models / data', de_DE='Modelle / Daten', es_ES='Modelos / datos', fr_FR='Modèles / données', ja_JP='モデル / データ', ko_KR='모델 / 데이터', ru_RU='Модели / данные')
add('其他', zh_CN='其他', zh_TW='其他', en_US='Other', de_DE='Sonstige', es_ES='Otros', fr_FR='Autre', ja_JP='その他', ko_KR='기타', ru_RU='Другое')

add('新标签页', zh_CN='新标签页', zh_TW='新索引標籤', en_US='New tab', de_DE='Neuer Tab', es_ES='Pestaña nueva', fr_FR='Nouvel onglet', ja_JP='新しいタブ', ko_KR='새 탭', ru_RU='Новая вкладка')
add('· 扫描中', zh_CN='· 扫描中', zh_TW='· 掃描中', en_US='· Scanning', de_DE='· Wird gescannt', es_ES='· Escaneando', fr_FR='· Analyse en cours', ja_JP='· スキャン中', ko_KR='· 검사 중', ru_RU='· Сканирование')

# ---------- 设置菜单 ----------
add('扫描线程', zh_CN='扫描线程', zh_TW='掃描執行緒', en_US='Scan threads', de_DE='Scan-Threads', es_ES='Hilos de escaneo', fr_FR='Threads d’analyse', ja_JP='スレッド数', ko_KR='검사 스레드', ru_RU='Потоки сканирования')
add('自动', zh_CN='自动', zh_TW='自動', en_US='Auto', de_DE='Automatisch', es_ES='Automático', fr_FR='Automatique', ja_JP='自動', ko_KR='자동', ru_RU='Авто')
add('{0} 线程', zh_CN='{0} 线程', zh_TW='{0} 執行緒', en_US='{0} threads', de_DE='{0} Threads', es_ES='{0} hilos', fr_FR='{0} threads', ja_JP='{0} スレッド', ko_KR='{0} 스레드', ru_RU='{0} потоков')
add('实时刷新率', zh_CN='实时刷新率', zh_TW='即時重新整理率', en_US='Live refresh rate', de_DE='Live-Aktualisierungsrate', es_ES='Tasa de actualización', fr_FR='Fréquence de rafraîchissement', ja_JP='リアルタイム更新レート', ko_KR='실시간 새로고침 빈도', ru_RU='Частота обновления')
add('10 fps（默认）', zh_CN='10 fps（默认）', zh_TW='10 fps（預設）', en_US='10 fps (default)', de_DE='10 fps (Standard)', es_ES='10 fps (predeterminado)', fr_FR='10 fps (par défaut)', ja_JP='10 fps（既定）', ko_KR='10 fps (기본)', ru_RU='10 fps (по умолчанию)')
add('{0} fps', zh_CN='{0} fps', zh_TW='{0} fps', en_US='{0} fps', de_DE='{0} fps', es_ES='{0} fps', fr_FR='{0} fps', ja_JP='{0} fps', ko_KR='{0} fps', ru_RU='{0} fps')
add('外观主题', zh_CN='外观主题', zh_TW='外觀主題', en_US='App theme', de_DE='App-Design', es_ES='Tema de la app', fr_FR='Thème de l’application', ja_JP='アプリのテーマ', ko_KR='앱 테마', ru_RU='Тема приложения')
add('浅色', zh_CN='浅色', zh_TW='淺色', en_US='Light', de_DE='Hell', es_ES='Claro', fr_FR='Clair', ja_JP='ライト', ko_KR='라이트', ru_RU='Светлая')
add('深色', zh_CN='深色', zh_TW='深色', en_US='Dark', de_DE='Dunkel', es_ES='Oscuro', fr_FR='Sombre', ja_JP='ダーク', ko_KR='다크', ru_RU='Тёмная')
add('导出当前视图为 TSV...', zh_CN='导出当前视图为 TSV...', zh_TW='匯出目前檢視為 TSV...', en_US='Export current view as TSV...', de_DE='Aktuelle Ansicht als TSV exportieren...', es_ES='Exportar vista actual como TSV...', fr_FR='Exporter la vue actuelle en TSV...', ja_JP='現在のビューを TSV にエクスポート...', ko_KR='현재 보기를 TSV로 내보내기...', ru_RU='Экспортировать текущий вид в TSV...')
add('关于 DiskMap', zh_CN='关于 DiskMap', zh_TW='關於 DiskMap', en_US='About DiskMap', de_DE='Über DiskMap', es_ES='Acerca de DiskMap', fr_FR='À propos de DiskMap', ja_JP='DiskMap について', ko_KR='DiskMap 정보', ru_RU='О DiskMap')

# ---------- 导出对话框 ----------
add('无法导出', zh_CN='无法导出', zh_TW='無法匯出', en_US='Cannot export', de_DE='Export nicht möglich', es_ES='No se puede exportar', fr_FR='Export impossible', ja_JP='エクスポートできません', ko_KR='내보낼 수 없습니다', ru_RU='Не удалось экспортировать')
add('请先完成一次扫描。', zh_CN='请先完成一次扫描。', zh_TW='請先完成一次掃描。', en_US='Please complete a scan first.', de_DE='Bitte zuerst einen Scan durchführen.', es_ES='Complete un escaneo primero.', fr_FR='Veuillez d’abord effectuer une analyse.', ja_JP='先にスキャンを完了してください。', ko_KR='먼저 검사를 완료하세요.', ru_RU='Сначала выполните сканирование.')
add('TSV 报告', zh_CN='TSV 报告', zh_TW='TSV 報告', en_US='TSV report', de_DE='TSV-Bericht', es_ES='Informe TSV', fr_FR='Rapport TSV', ja_JP='TSV レポート', ko_KR='TSV 보고서', ru_RU='Отчёт TSV')
add('正在导出 TSV...', zh_CN='正在导出 TSV...', zh_TW='正在匯出 TSV...', en_US='Exporting TSV...', de_DE='TSV wird exportiert...', es_ES='Exportando TSV...', fr_FR='Export TSV en cours...', ja_JP='TSV をエクスポート中...', ko_KR='TSV 내보내는 중...', ru_RU='Экспорт TSV...')
add('已导出 TSV：{0}（{1} 字节）', zh_CN='已导出 TSV：{0}（{1} 字节）', zh_TW='已匯出 TSV：{0}（{1} 位元組）', en_US='Exported TSV: {0} ({1} bytes)', de_DE='TSV exportiert: {0} ({1} Bytes)', es_ES='TSV exportado: {0} ({1} bytes)', fr_FR='TSV exporté : {0} ({1} octets)', ja_JP='TSV をエクスポートしました: {0}（{1} バイト）', ko_KR='TSV 내보냄: {0} ({1} 바이트)', ru_RU='TSV экспортирован: {0} ({1} байт)')
add('导出失败', zh_CN='导出失败', zh_TW='匯出失敗', en_US='Export failed', de_DE='Export fehlgeschlagen', es_ES='Error al exportar', fr_FR='Échec de l’export', ja_JP='エクスポートに失敗しました', ko_KR='내보내기 실패', ru_RU='Ошибка экспорта')

# ---------- 关于对话框 ----------
add('关于 DiskMap 1.1.1', zh_CN='关于 DiskMap 1.1.1', zh_TW='關於 DiskMap 1.1.1', en_US='About DiskMap 1.1.1', de_DE='Über DiskMap 1.1.1', es_ES='Acerca de DiskMap 1.1.1', fr_FR='À propos de DiskMap 1.1.1', ja_JP='DiskMap 1.1.1 について', ko_KR='DiskMap 1.1.1 정보', ru_RU='О DiskMap 1.1.1')
add('极速磁盘空间分析工具', zh_CN='极速磁盘空间分析工具', zh_TW='極速磁碟空間分析工具', en_US='Fast disk space analyzer', de_DE='Schneller Datenträger-Analyzer', es_ES='Analizador de espacio rápido', fr_FR='Analyseur d’espace disque rapide', ja_JP='高速ディスク領域分析ツール', ko_KR='고속 디스크 공간 분석 도구', ru_RU='Быстрый анализатор дискового пространства')
add('· 扫描核心：Rust 多线程 FindFirstFileExW，稀疏/压缩文件按实际占用统计', zh_CN='· 扫描核心：Rust 多线程 FindFirstFileExW，稀疏/压缩文件按实际占用统计', zh_TW='· 掃描核心：Rust 多執行緒 FindFirstFileExW，稀疏/壓縮檔案依實際佔用統計', en_US='· Scan engine: Rust multi-threaded FindFirstFileExW, sparse/compressed files counted by actual allocation', de_DE='· Scan-Kern: Rust-Multithreading FindFirstFileExW, Sparse-/komprimierte Dateien nach tatsächlicher Belegung', es_ES='· Motor de escaneo: FindFirstFileExW multiproceso en Rust, archivos dispersos/comprimidos por ocupación real', fr_FR='· Moteur d’analyse : FindFirstFileExW multithread en Rust, fichiers clairsemés/compressés comptés par allocation réelle', ja_JP='· スキャンエンジン: Rust マルチスレッド FindFirstFileExW、スパース/圧縮ファイルは実割り当てで集計', ko_KR='· 검사 엔진: Rust 다중 스레드 FindFirstFileExW, 스파스/압축 파일은 실제 할당 기준 집계', ru_RU='· Ядро сканирования: многопоточный FindFirstFileExW на Rust, разреженные/сжатые файлы по фактическому размеру')
add('· 扫描过程中按已扫描内容实时重排矩形树图（刷新率可在设置中调整，默认 10 fps）', zh_CN='· 扫描过程中按已扫描内容实时重排矩形树图（刷新率可在设置中调整，默认 10 fps）', zh_TW='· 掃描過程中依已掃描內容即時重排矩形樹圖（重新整理率可在設定中調整，預設 10 fps）', en_US='· Treemap reflows live during scanning (refresh rate adjustable in settings, default 10 fps)', de_DE='· Treemap wird während des Scans live neu angeordnet (Aktualisierungsrate in Einstellungen einstellbar, Standard 10 fps)', es_ES='· El treemap se reordena en vivo durante el escaneo (tasa ajustable en ajustes, 10 fps por defecto)', fr_FR='· Le treemap se réorganise en direct pendant l’analyse (fréquence réglable dans les paramètres, 10 fps par défaut)', ja_JP='· スキャン中にツリーマップをリアルタイム再配置（更新レートは設定で変更可、既定 10 fps）', ko_KR='· 검사 중 트리맵 실시간 재배치 (새로고침 빈도는 설정에서 조정, 기본 10 fps)', ru_RU='· Treemap перестраивается в реальном времени во время сканирования (частота настраивается, по умолчанию 10 fps)')
add('· 界面：WinUI 3 (Fluent Design) + Win2D 矩形树图', zh_CN='· 界面：WinUI 3 (Fluent Design) + Win2D 矩形树图', zh_TW='· 介面：WinUI 3 (Fluent Design) + Win2D 矩形樹圖', en_US='· UI: WinUI 3 (Fluent Design) + Win2D treemap', de_DE='· Oberfläche: WinUI 3 (Fluent Design) + Win2D-Treemap', es_ES='· Interfaz: WinUI 3 (Fluent Design) + treemap Win2D', fr_FR='· Interface : WinUI 3 (Fluent Design) + treemap Win2D', ja_JP='· UI: WinUI 3 (Fluent Design) + Win2D ツリーマップ', ko_KR='· UI: WinUI 3 (Fluent Design) + Win2D 트리맵', ru_RU='· Интерфейс: WinUI 3 (Fluent Design) + Win2D treemap')
add('· 分屏：每个容器都是完整独立面板（自带工具栏与树图）', zh_CN='· 分屏：每个容器都是完整独立面板（自带工具栏与树图）', zh_TW='· 分割畫面：每個容器都是完整獨立面板（附帶工具列與樹圖）', en_US='· Split view: each pane is a full independent panel (own toolbar and treemap)', de_DE='· Geteilt: jeder Bereich ist ein eigenständiges Panel (eigene Symbolleiste und Treemap)', es_ES='· Vista dividida: cada panel es independiente (barra de herramientas y treemap propios)', fr_FR='· Vue fractionnée : chaque volet est un panneau indépendant (barre d’outils et treemap propres)', ja_JP='· 分割ビュー: 各ペインは独立したパネル（専用ツールバーとツリーマップ）', ko_KR='· 분할 보기: 각 창은 독립 패널 (자체 도구 모음 및 트리맵)', ru_RU='· Разделение: каждая панель независима (своя панель инструментов и treemap)')
add('命令行用法（同一可执行文件）：', zh_CN='命令行用法（同一可执行文件）：', zh_TW='命令列用法（同一執行檔）：', en_US='Command line usage (same executable):', de_DE='Befehlszeile (dieselbe EXE):', es_ES='Uso de línea de comandos (mismo ejecutable):', fr_FR='Utilisation en ligne de commande (même exécutable) :', ja_JP='コマンドライン用法（同じ実行ファイル）:', ko_KR='명령줄 사용법 (동일 실행 파일):', ru_RU='Использование из командной строки (тот же exe):')
add('双击文件夹方块放大查看；右键方块打开资源管理器或复制路径。', zh_CN='双击文件夹方块放大查看；右键方块打开资源管理器或复制路径。', zh_TW='按兩下資料夾方塊放大檢視；右鍵方塊開啟檔案總管或複製路徑。', en_US='Double-click a folder tile to zoom in; right-click a tile to open Explorer or copy its path.', de_DE='Doppelklick auf eine Ordnerkachel zum Vergrößern; Rechtsklick öffnet Explorer oder kopiert den Pfad.', es_ES='Doble clic en una casilla de carpeta para ampliar; clic derecho abre el Explorador o copia la ruta.', fr_FR='Double-cliquez sur une tuile de dossier pour zoomer ; clic droit pour ouvrir l’Explorateur ou copier le chemin.', ja_JP='フォルダーのタイルをダブルクリックで拡大、右クリックでエクスプローラーを開くかパスをコピー。', ko_KR='폴더 타일을 두 번 클릭하면 확대, 마우스 오른쪽 클릭으로 탐색기 열기 또는 경로 복사.', ru_RU='Двойной щелчок по плитке папки — увеличить; правый клик — открыть Проводник или скопировать путь.')

# ---------- 工具栏 ----------
add('后退', zh_CN='后退', zh_TW='上一页', en_US='Back', de_DE='Zurück', es_ES='Atrás', fr_FR='Retour', ja_JP='戻る', ko_KR='뒤로', ru_RU='Назад')
add('上一级文件夹', zh_CN='上一级文件夹', zh_TW='上層資料夾', en_US='Parent folder', de_DE='Übergeordneter Ordner', es_ES='Carpeta superior', fr_FR='Dossier parent', ja_JP='親フォルダー', ko_KR='상위 폴더', ru_RU='Родительская папка')
add('返回扫描根目录', zh_CN='返回扫描根目录', zh_TW='返回掃描根目錄', en_US='Back to scan root', de_DE='Zum Scan-Stammverzeichnis', es_ES='Volver a la raíz del escaneo', fr_FR='Retour à la racine d’analyse', ja_JP='スキャン起点に戻る', ko_KR='검사 루트로 이동', ru_RU='К корню сканирования')
add('输入或选择要扫描的磁盘 / 文件夹路径', zh_CN='输入或选择要扫描的磁盘 / 文件夹路径', zh_TW='輸入或選擇要掃描的磁碟 / 資料夾路徑', en_US='Enter or select a drive / folder path to scan', de_DE='Laufwerk-/Ordnerpfad zum Scannen eingeben oder auswählen', es_ES='Escriba o seleccione una unidad / ruta de carpeta para escanear', fr_FR='Saisissez ou sélectionnez un lecteur / dossier à analyser', ja_JP='スキャンするドライブ / フォルダーのパスを入力または選択', ko_KR='검사할 드라이브 / 폴더 경로를 입력하거나 선택', ru_RU='Введите или выберите диск / папку для сканирования')
add('输入路径自动提示子文件夹，按 Enter 开始扫描', zh_CN='输入路径自动提示子文件夹，按 Enter 开始扫描', zh_TW='輸入路徑會自動提示子資料夾，按 Enter 開始掃描', en_US='Suggests subfolders as you type; press Enter to start scanning', de_DE='Unterordner werden beim Tippen vorgeschlagen; Enter startet den Scan', es_ES='Sugiere subcarpetas al escribir; pulse Enter para escanear', fr_FR='Suggère les sous-dossiers pendant la saisie ; Entrée lance l’analyse', ja_JP='入力時にサブフォルダーを候補表示、Enter でスキャン開始', ko_KR='입력 시 하위 폴더 제안, Enter로 검사 시작', ru_RU='Подсказывает вложенные папки при вводе; Enter запускает сканирование')
add('浏览文件夹', zh_CN='浏览文件夹', zh_TW='瀏覽資料夾', en_US='Browse folder', de_DE='Ordner auswählen', es_ES='Examinar carpeta', fr_FR='Parcourir un dossier', ja_JP='フォルダーを参照', ko_KR='폴더 찾아보기', ru_RU='Выбрать папку')
add('过滤: *.mp4;>1GB;|*.tmp', zh_CN='过滤: *.mp4;>1GB;|*.tmp', zh_TW='篩選: *.mp4;>1GB;|*.tmp', en_US='Filter: *.mp4;>1GB;|*.tmp', de_DE='Filter: *.mp4;>1GB;|*.tmp', es_ES='Filtro: *.mp4;>1GB;|*.tmp', fr_FR='Filtre : *.mp4;>1GB;|*.tmp', ja_JP='フィルター: *.mp4;>1GB;|*.tmp', ko_KR='필터: *.mp4;>1GB;|*.tmp', ru_RU='Фильтр: *.mp4;>1GB;|*.tmp')
add('SpaceSniffer 风格过滤：文件名掩码(* ?)；大小(> < >= <=，如 >100MB)；排除前缀 |；文件夹掩码 \\name；多项用 ; 分隔', zh_CN='SpaceSniffer 风格过滤：文件名掩码(* ?)；大小(> < >= <=，如 >100MB)；排除前缀 |；文件夹掩码 \\name；多项用 ; 分隔', zh_TW='SpaceSniffer 風格篩選：檔案名稱遮罩(* ?)；大小(> < >= <=，如 >100MB)；排除前置詞 |；資料夾遮罩 \\name；多項用 ; 分隔', en_US='SpaceSniffer-style filter: name wildcards (* ?); size (> < >= <=, e.g. >100MB); exclude prefix |; folder mask \\name; separate multiple with ;', de_DE='SpaceSniffer-Filter: Namenswildcards (* ?); Größe (> < >= <=, z. B. >100MB); Ausschluss-Präfix |; Ordner-Maske \\name; mehrere mit ; trennen', es_ES='Filtro estilo SpaceSniffer: comodines de nombre (* ?); tamaño (> < >= <=, p. ej. >100MB); prefijo de exclusión |; máscara de carpeta \\name; separar varios con ;', fr_FR='Filtre style SpaceSniffer : jokers de nom (* ?) ; taille (> < >= <=, ex. >100MB) ; préfixe d’exclusion | ; masque de dossier \\name ; séparer plusieurs avec ;', ja_JP='SpaceSniffer 形式フィルター: 名前のワイルドカード(* ?)、サイズ(> < >= <=、例 >100MB)、除外接頭辞 |、フォルダー マスク \\name、複数は ; で区切る', ko_KR='SpaceSniffer 스타일 필터: 이름 와일드카드(* ?), 크기(> < >= <=, 예: >100MB), 제외 접두사 |, 폴더 마스크 \\name, 여러 항목은 ;로 구분', ru_RU='Фильтр в стиле SpaceSniffer: шаблоны имени (* ?); размер (> < >= <=, напр. >100MB); префикс исключения |; шаблон папки \\name; несколько через ;')
add('扫描', zh_CN='扫描', zh_TW='掃描', en_US='Scan', de_DE='Scannen', es_ES='Escanear', fr_FR='Analyser', ja_JP='スキャン', ko_KR='검사', ru_RU='Сканировать')
add('开始扫描 (路径框中按 Enter 也可开始)', zh_CN='开始扫描 (路径框中按 Enter 也可开始)', zh_TW='開始掃描 (在路徑框按 Enter 亦可開始)', en_US='Start scan (press Enter in the path box to start too)', de_DE='Scan starten (Enter im Pfadfeld startet ebenfalls)', es_ES='Iniciar escaneo (Enter en la ruta también inicia)', fr_FR='Lancer l’analyse (Entrée dans le chemin lance aussi)', ja_JP='スキャン開始 (パス欄で Enter でも開始)', ko_KR='검사 시작 (경로 입력란에서 Enter로도 시작)', ru_RU='Начать сканирование (Enter в поле пути тоже запускает)')
add('关闭当前页面（分屏时关闭此容器）', zh_CN='关闭当前页面（分屏时关闭此容器）', zh_TW='關閉目前頁面（分割時關閉此容器）', en_US='Close current page (closes this pane when split)', de_DE='Aktuelle Seite schließen (schließt diesen Bereich bei Teilung)', es_ES='Cerrar página actual (cierra este panel al dividir)', fr_FR='Fermer la page actuelle (ferme ce volet en mode fractionné)', ja_JP='現在のページを閉じる (分割時はこのペインを閉じる)', ko_KR='현재 페이지 닫기 (분할 시 이 창 닫기)', ru_RU='Закрыть текущую страницу (закрывает панель при разделении)')
add('取消', zh_CN='取消', zh_TW='取消', en_US='Cancel', de_DE='Abbrechen', es_ES='Cancelar', fr_FR='Annuler', ja_JP='キャンセル', ko_KR='취소', ru_RU='Отмена')
add('正在取消扫描...', zh_CN='正在取消扫描...', zh_TW='正在取消掃描...', en_US='Cancelling scan...', de_DE='Scan wird abgebrochen...', es_ES='Cancelando escaneo...', fr_FR='Annulation de l’analyse...', ja_JP='スキャンをキャンセル中...', ko_KR='검사 취소 중...', ru_RU='Отмена сканирования...')

# ---------- 悬停详情 ----------
add('占用空间', zh_CN='占用空间', zh_TW='佔用空間', en_US='Disk usage', de_DE='Belegter Speicher', es_ES='Espacio ocupado', fr_FR='Espace occupé', ja_JP='使用領域', ko_KR='사용 공간', ru_RU='Занято на диске')
add('逻辑大小', zh_CN='逻辑大小', zh_TW='邏輯大小', en_US='Logical size', de_DE='Logische Größe', es_ES='Tamaño lógico', fr_FR='Taille logique', ja_JP='論理サイズ', ko_KR='논리 크기', ru_RU='Логический размер')
add('占当前视图', zh_CN='占当前视图', zh_TW='佔目前檢視', en_US='Share of view', de_DE='Anteil der Ansicht', es_ES='Porcentaje de la vista', fr_FR='Part de la vue', ja_JP='ビュー内の割合', ko_KR='현재 보기 비율', ru_RU='Доля в текущем виде')
add('占扫描根目录', zh_CN='占扫描根目录', zh_TW='佔掃描根目錄', en_US='Share of scan root', de_DE='Anteil am Scan-Stamm', es_ES='Porcentaje de la raíz', fr_FR='Part de la racine d’analyse', ja_JP='スキャン起点に対する割合', ko_KR='검사 루트 대비 비율', ru_RU='Доля от корня сканирования')
add('包含 {0} 个文件 · {1} 个子文件夹', zh_CN='包含 {0} 个文件 · {1} 个子文件夹', zh_TW='包含 {0} 個檔案 · {1} 個子資料夾', en_US='Contains {0} files · {1} subfolders', de_DE='Enthält {0} Dateien · {1} Unterordner', es_ES='Contiene {0} archivos · {1} subcarpetas', fr_FR='Contient {0} fichiers · {1} sous-dossiers', ja_JP='{0} 個のファイル · {1} 個のサブフォルダーを含む', ko_KR='파일 {0}개 · 하위 폴더 {1}개 포함', ru_RU='Содержит файлов: {0} · вложенных папок: {1}')
add('无扩展名', zh_CN='无扩展名', zh_TW='無副檔名', en_US='No extension', de_DE='Keine Erweiterung', es_ES='Sin extensión', fr_FR='Sans extension', ja_JP='拡張子なし', ko_KR='확장자 없음', ru_RU='Без расширения')
add('文件 · {0} · {1}', zh_CN='文件 · {0} · {1}', zh_TW='檔案 · {0} · {1}', en_US='File · {0} · {1}', de_DE='Datei · {0} · {1}', es_ES='Archivo · {0} · {1}', fr_FR='Fichier · {0} · {1}', ja_JP='ファイル · {0} · {1}', ko_KR='파일 · {0} · {1}', ru_RU='Файл · {0} · {1}')
add('位于 {0} · 实际分配 {1} 字节', zh_CN='位于 {0} · 实际分配 {1} 字节', zh_TW='位於 {0} · 實際配置 {1} 位元組', en_US='In {0} · {1} bytes allocated', de_DE='In {0} · {1} Bytes belegt', es_ES='En {0} · {1} bytes asignados', fr_FR='Dans {0} · {1} octets alloués', ja_JP='{0} 内 · 実割り当て {1} バイト', ko_KR='{0}에 위치 · 실제 할당 {1}바이트', ru_RU='В {0} · выделено {1} байт')

# ---------- 空状态 ----------
add('选择一个磁盘或文件夹开始扫描', zh_CN='选择一个磁盘或文件夹开始扫描', zh_TW='選擇一個磁碟或資料夾開始掃描', en_US='Select a drive or folder to start scanning', de_DE='Laufwerk oder Ordner zum Scannen auswählen', es_ES='Seleccione una unidad o carpeta para escanear', fr_FR='Sélectionnez un lecteur ou dossier pour analyser', ja_JP='ドライブまたはフォルダーを選択してスキャン開始', ko_KR='드라이브 또는 폴더를 선택해 검사 시작', ru_RU='Выберите диск или папку для сканирования')
add('Rust 多线程极速扫描 · 矩形树图直观展示空间占用', zh_CN='Rust 多线程极速扫描 · 矩形树图直观展示空间占用', zh_TW='Rust 多執行緒極速掃描 · 矩形樹圖直觀顯示空間佔用', en_US='Fast multi-threaded Rust scanning · treemap visualizes disk usage', de_DE='Schnelles Multithreading-Rust-Scanning · Treemap zeigt Speicherbelegung', es_ES='Escaneo rápido multiproceso en Rust · el treemap muestra el espacio ocupado', fr_FR='Analyse Rust multithread rapide · le treemap visualise l’occupation', ja_JP='Rust マルチスレッド高速スキャン · ツリーマップで使用領域を可視化', ko_KR='Rust 다중 스레드 고속 검사 · 트리맵으로 공간 사용량 시각화', ru_RU='Быстрое многопоточное сканирование на Rust · treemap показывает занятое место')
add('{0} · 空闲 {1}', zh_CN='{0}  ·  空闲 {1}', zh_TW='{0}  ·  可用 {1}', en_US='{0}  ·  {1} free', de_DE='{0}  ·  {1} frei', es_ES='{0}  ·  {1} libres', fr_FR='{0}  ·  {1} libres', ja_JP='{0}  ·  空き {1}', ko_KR='{0}  ·  여유 {1}', ru_RU='{0}  ·  свободно {1}')

# ---------- 扫描过程状态 ----------
add('无法选择文件夹', zh_CN='无法选择文件夹', zh_TW='無法選擇資料夾', en_US='Cannot select folder', de_DE='Ordner kann nicht ausgewählt werden', es_ES='No se puede seleccionar la carpeta', fr_FR='Impossible de sélectionner le dossier', ja_JP='フォルダーを選択できません', ko_KR='폴더를 선택할 수 없습니다', ru_RU='Не удалось выбрать папку')
add('无法扫描', zh_CN='无法扫描', zh_TW='無法掃描', en_US='Cannot scan', de_DE='Scan nicht möglich', es_ES='No se puede escanear', fr_FR='Analyse impossible', ja_JP='スキャンできません', ko_KR='검사할 수 없습니다', ru_RU='Не удалось сканировать')
add('请输入要扫描的磁盘或文件夹路径。', zh_CN='请输入要扫描的磁盘或文件夹路径。', zh_TW='請輸入要掃描的磁碟或資料夾路徑。', en_US='Please enter a drive or folder path to scan.', de_DE='Bitte Laufwerk- oder Ordnerpfad zum Scannen eingeben.', es_ES='Introduzca una unidad o ruta de carpeta para escanear.', fr_FR='Veuillez saisir un lecteur ou un chemin de dossier à analyser.', ja_JP='スキャンするドライブまたはフォルダーのパスを入力してください。', ko_KR='검사할 드라이브 또는 폴더 경로를 입력하세요.', ru_RU='Введите путь к диску или папке для сканирования.')
add('找不到目录：{0}', zh_CN='找不到目录：{0}', zh_TW='找不到目錄：{0}', en_US='Directory not found: {0}', de_DE='Verzeichnis nicht gefunden: {0}', es_ES='Directorio no encontrado: {0}', fr_FR='Répertoire introuvable : {0}', ja_JP='ディレクトリが見つかりません: {0}', ko_KR='디렉터리를 찾을 수 없습니다: {0}', ru_RU='Каталог не найден: {0}')
add('正在扫描 {0} ...', zh_CN='正在扫描 {0} ...', zh_TW='正在掃描 {0} ...', en_US='Scanning {0} ...', de_DE='Scanne {0} ...', es_ES='Escaneando {0} ...', fr_FR='Analyse de {0} ...', ja_JP='{0} をスキャン中...', ko_KR='{0} 검사 중...', ru_RU='Сканирование {0} ...')
add('扫描失败', zh_CN='扫描失败', zh_TW='掃描失敗', en_US='Scan failed', de_DE='Scan fehlgeschlagen', es_ES='Error al escanear', fr_FR='Échec de l’analyse', ja_JP='スキャンに失敗しました', ko_KR='검사 실패', ru_RU='Ошибка сканирования')
add('扫描后处理失败', zh_CN='扫描后处理失败', zh_TW='掃描後處理失敗', en_US='Post-scan processing failed', de_DE='Nachverarbeitung fehlgeschlagen', es_ES='Error en el postprocesamiento', fr_FR='Échec du traitement post-analyse', ja_JP='スキャン後処理に失敗しました', ko_KR='검사 후 처리 실패', ru_RU='Ошибка обработки после сканирования')
add('正在扫描 {0} · 文件夹 {1} · 文件 {2} · 占用 {3} · {4} 秒', zh_CN='正在扫描 {0} · 文件夹 {1} · 文件 {2} · 占用 {3} · {4} 秒', zh_TW='正在掃描 {0} · 資料夾 {1} · 檔案 {2} · 佔用 {3} · {4} 秒', en_US='Scanning {0} · folders {1} · files {2} · used {3} · {4} s', de_DE='Scanne {0} · Ordner {1} · Dateien {2} · belegt {3} · {4} s', es_ES='Escaneando {0} · carpetas {1} · archivos {2} · ocupado {3} · {4} s', fr_FR='Analyse de {0} · dossiers {1} · fichiers {2} · occupé {3} · {4} s', ja_JP='{0} をスキャン中 · フォルダー {1} · ファイル {2} · 使用 {3} · {4} 秒', ko_KR='{0} 검사 중 · 폴더 {1} · 파일 {2} · 사용 {3} · {4}초', ru_RU='Сканирование {0} · папок {1} · файлов {2} · занято {3} · {4} с')
add('已取消扫描', zh_CN='已取消扫描', zh_TW='已取消掃描', en_US='Scan cancelled', de_DE='Scan abgebrochen', es_ES='Escaneo cancelado', fr_FR='Analyse annulée', ja_JP='スキャンをキャンセルしました', ko_KR='검사가 취소되었습니다', ru_RU='Сканирование отменено')
add('路径无效或不是文件夹：{0}', zh_CN='路径无效或不是文件夹：{0}', zh_TW='路徑無效或不是資料夾：{0}', en_US='Invalid path or not a folder: {0}', de_DE='Ungültiger Pfad oder kein Ordner: {0}', es_ES='Ruta no válida o no es carpeta: {0}', fr_FR='Chemin invalide ou pas un dossier : {0}', ja_JP='パスが無効またはフォルダーではありません: {0}', ko_KR='경로가 유효하지 않거나 폴더가 아닙니다: {0}', ru_RU='Недопустимый путь или не папка: {0}')
add('扫描线程启动失败。', zh_CN='扫描线程启动失败。', zh_TW='掃描執行緒啟動失敗。', en_US='Failed to start scan thread.', de_DE='Scan-Thread konnte nicht gestartet werden.', es_ES='No se pudo iniciar el hilo de escaneo.', fr_FR='Échec du démarrage du thread d’analyse.', ja_JP='スキャンスレッドを開始できませんでした。', ko_KR='검사 스레드를 시작하지 못했습니다.', ru_RU='Не удалось запустить поток сканирования.')
add('无法读取扫描结果。', zh_CN='无法读取扫描结果。', zh_TW='無法讀取掃描結果。', en_US='Cannot read scan results.', de_DE='Scanergebnisse können nicht gelesen werden.', es_ES='No se pueden leer los resultados.', fr_FR='Impossible de lire les résultats d’analyse.', ja_JP='スキャン結果を読み取れません。', ko_KR='검사 결과를 읽을 수 없습니다.', ru_RU='Не удалось прочитать результаты сканирования.')

# ---------- 状态栏 ----------
add('{0} 个文件夹 · {1} 个文件 · 占用 {2} · 逻辑 {3} · 耗时 {4} 秒', zh_CN='{0} 个文件夹 · {1} 个文件 · 占用 {2} · 逻辑 {3} · 耗时 {4} 秒', zh_TW='{0} 個資料夾 · {1} 個檔案 · 佔用 {2} · 邏輯 {3} · 耗時 {4} 秒', en_US='{0} folders · {1} files · used {2} · logical {3} · {4} s', de_DE='{0} Ordner · {1} Dateien · belegt {2} · logisch {3} · {4} s', es_ES='{0} carpetas · {1} archivos · ocupado {2} · lógico {3} · {4} s', fr_FR='{0} dossiers · {1} fichiers · occupé {2} · logique {3} · {4} s', ja_JP='フォルダー {0} · ファイル {1} · 使用 {2} · 論理 {3} · {4} 秒', ko_KR='폴더 {0} · 파일 {1} · 사용 {2} · 논리 {3} · {4}초', ru_RU='папок {0} · файлов {1} · занято {2} · логически {3} · {4} с')
add(' · 已过滤：{0}（匹配文件 {1} 个）', zh_CN=' · 已过滤：{0}（匹配文件 {1} 个）', zh_TW=' · 已篩選：{0}（符合檔案 {1} 個）', en_US=' · filtered: {0} ({1} matching files)', de_DE=' · gefiltert: {0} ({1} passende Dateien)', es_ES=' · filtrado: {0} ({1} archivos coincidentes)', fr_FR=' · filtré : {0} ({1} fichiers correspondants)', ja_JP=' · フィルター: {0} (一致ファイル {1} 個)', ko_KR=' · 필터: {0} (일치 파일 {1}개)', ru_RU=' · фильтр: {0} (совпало файлов: {1})')
add('当前视图：{0}（占根目录 {1}）', zh_CN='当前视图：{0}（占根目录 {1}）', zh_TW='目前檢視：{0}（佔根目錄 {1}）', en_US='Current view: {0} ({1} of root)', de_DE='Aktuelle Ansicht: {0} ({1} vom Stamm)', es_ES='Vista actual: {0} ({1} de la raíz)', fr_FR='Vue actuelle : {0} ({1} de la racine)', ja_JP='現在のビュー: {0} (ルートの {1})', ko_KR='현재 보기: {0} (루트의 {1})', ru_RU='Текущий вид: {0} ({1} от корня)')
add('正在扫描…', zh_CN='正在扫描…', zh_TW='正在掃描…', en_US='Scanning…', de_DE='Wird gescannt…', es_ES='Escaneando…', fr_FR='Analyse en cours…', ja_JP='スキャン中…', ko_KR='검사 중…', ru_RU='Сканирование…')
add('当前视图没有可显示的占用项', zh_CN='当前视图没有可显示的占用项', zh_TW='目前檢視沒有可顯示的佔用項目', en_US='No items to display in the current view', de_DE='Keine anzeigbaren Elemente in der Ansicht', es_ES='No hay elementos para mostrar en la vista actual', fr_FR='Aucun élément à afficher dans la vue actuelle', ja_JP='現在のビューに表示できる項目がありません', ko_KR='현재 보기에 표시할 항목이 없습니다', ru_RU='Нет элементов для отображения в текущем виде')

# ---------- 右键菜单 ----------
add('剪切', zh_CN='剪切', zh_TW='剪下', en_US='Cut', de_DE='Ausschneiden', es_ES='Cortar', fr_FR='Couper', ja_JP='切り取り', ko_KR='잘라내기', ru_RU='Вырезать')
add('剪切选中的 {0} 项', zh_CN='剪切选中的 {0} 项', zh_TW='剪下選取的 {0} 項', en_US='Cut {0} selected items', de_DE='{0} ausgewählte Elemente ausschneiden', es_ES='Cortar {0} elementos seleccionados', fr_FR='Couper {0} éléments sélectionnés', ja_JP='選択中の {0} 項目を切り取り', ko_KR='선택한 {0}개 잘라내기', ru_RU='Вырезать выбранных: {0}')
add('复制选中的 {0} 项', zh_CN='复制选中的 {0} 项', zh_TW='複製選取的 {0} 項', en_US='Copy {0} selected items', de_DE='{0} ausgewählte Elemente kopieren', es_ES='Copiar {0} elementos seleccionados', fr_FR='Copier {0} éléments sélectionnés', ja_JP='選択中の {0} 項目をコピー', ko_KR='선택한 {0}개 복사', ru_RU='Копировать выбранных: {0}')
add('粘贴', zh_CN='粘贴', zh_TW='貼上', en_US='Paste', de_DE='Einfügen', es_ES='Pegar', fr_FR='Coller', ja_JP='貼り付け', ko_KR='붙여넣기', ru_RU='Вставить')
add('粘贴到此文件夹', zh_CN='粘贴到此文件夹', zh_TW='貼上至此資料夾', en_US='Paste into this folder', de_DE='In diesen Ordner einfügen', es_ES='Pegar en esta carpeta', fr_FR='Coller dans ce dossier', ja_JP='このフォルダーに貼り付け', ko_KR='이 폴더에 붙여넣기', ru_RU='Вставить в эту папку')
add('重命名', zh_CN='重命名', zh_TW='重新命名', en_US='Rename', de_DE='Umbenennen', es_ES='Renombrar', fr_FR='Renommer', ja_JP='名前を変更', ko_KR='이름 바꾸기', ru_RU='Переименовать')
add('删除到回收站', zh_CN='删除到回收站', zh_TW='刪除到資源回收筒', en_US='Move to Recycle Bin', de_DE='In den Papierkorb verschieben', es_ES='Mover a la papelera', fr_FR='Déplacer vers la Corbeille', ja_JP='ごみ箱に移動', ko_KR='휴지통으로 이동', ru_RU='Переместить в корзину')
add('删除选中的 {0} 项到回收站', zh_CN='删除选中的 {0} 项到回收站', zh_TW='刪除選取的 {0} 項到資源回收筒', en_US='Move {0} selected items to Recycle Bin', de_DE='{0} ausgewählte Elemente in den Papierkorb', es_ES='Mover {0} elementos a la papelera', fr_FR='Déplacer {0} éléments vers la Corbeille', ja_JP='選択中の {0} 項目をごみ箱に移動', ko_KR='선택한 {0}개를 휴지통으로 이동', ru_RU='Переместить {0} элементов в корзину')
add('放大查看', zh_CN='放大查看', zh_TW='放大檢視', en_US='Zoom in', de_DE='Vergrößern', es_ES='Ampliar', fr_FR='Zoomer', ja_JP='拡大表示', ko_KR='확대', ru_RU='Увеличить')
add('在资源管理器中打开', zh_CN='在资源管理器中打开', zh_TW='在檔案總管中開啟', en_US='Open in File Explorer', de_DE='Im Explorer öffnen', es_ES='Abrir en el Explorador', fr_FR='Ouvrir dans l’Explorateur', ja_JP='エクスプローラーで開く', ko_KR='탐색기에서 열기', ru_RU='Открыть в Проводнике')
add('在资源管理器中显示', zh_CN='在资源管理器中显示', zh_TW='在檔案總管中顯示', en_US='Show in File Explorer', de_DE='Im Explorer anzeigen', es_ES='Mostrar en el Explorador', fr_FR='Afficher dans l’Explorateur', ja_JP='エクスプローラーで表示', ko_KR='탐색기에서 표시', ru_RU='Показать в Проводнике')
add('复制路径', zh_CN='复制路径', zh_TW='複製路徑', en_US='Copy path', de_DE='Pfad kopieren', es_ES='Copiar ruta', fr_FR='Copier le chemin', ja_JP='パスをコピー', ko_KR='경로 복사', ru_RU='Копировать путь')
add('显示更多选项', zh_CN='显示更多选项', zh_TW='顯示更多選項', en_US='Show more options', de_DE='Weitere Optionen anzeigen', es_ES='Mostrar más opciones', fr_FR='Afficher plus d’options', ja_JP='その他のオプションを表示', ko_KR='추가 옵션 표시', ru_RU='Показать дополнительные параметры')
add('向右分屏', zh_CN='向右分屏', zh_TW='向右分割畫面', en_US='Split right', de_DE='Nach rechts teilen', es_ES='Dividir a la derecha', fr_FR='Fractionner à droite', ja_JP='右に分割', ko_KR='오른쪽으로 분할', ru_RU='Разделить вправо')

# ---------- 文件操作结果 / 错误 ----------
add('无法打开系统右键菜单', zh_CN='无法打开系统右键菜单', zh_TW='無法開啟系統右鍵選單', en_US='Cannot open system context menu', de_DE='Systemkontextmenü kann nicht geöffnet werden', es_ES='No se puede abrir el menú contextual', fr_FR='Impossible d’ouvrir le menu contextuel', ja_JP='システムのコンテキスト メニューを開けません', ko_KR='시스템 상황 메뉴를 열 수 없습니다', ru_RU='Не удалось открыть системное контекстное меню')
add('该项目可能已被移动、删除或无法访问。', zh_CN='该项目可能已被移动、删除或无法访问。', zh_TW='該項目可能已移動、刪除或無法存取。', en_US='The item may have been moved, deleted, or is inaccessible.', de_DE='Das Element wurde möglicherweise verschoben, gelöscht oder ist nicht zugänglich.', es_ES='El elemento puede haberse movido, eliminado o ser inaccesible.', fr_FR='L’élément a peut-être été déplacé, supprimé ou est inaccessible.', ja_JP='項目が移動・削除されたか、アクセスできません。', ko_KR='항목이 이동 또는 삭제되었거나 액세스할 수 없습니다.', ru_RU='Элемент мог быть перемещён, удалён или недоступен.')
add('无法打开资源管理器', zh_CN='无法打开资源管理器', zh_TW='無法開啟檔案總管', en_US='Cannot open File Explorer', de_DE='Explorer kann nicht geöffnet werden', es_ES='No se puede abrir el Explorador', fr_FR='Impossible d’ouvrir l’Explorateur', ja_JP='エクスプローラーを開けません', ko_KR='탐색기를 열 수 없습니다', ru_RU='Не удалось открыть Проводник')
add('已复制路径', zh_CN='已复制路径', zh_TW='已複製路徑', en_US='Path copied', de_DE='Pfad kopiert', es_ES='Ruta copiada', fr_FR='Chemin copié', ja_JP='パスをコピーしました', ko_KR='경로를 복사했습니다', ru_RU='Путь скопирован')
add('已复制 {0} 个路径', zh_CN='已复制 {0} 个路径', zh_TW='已複製 {0} 個路徑', en_US='Copied {0} paths', de_DE='{0} Pfade kopiert', es_ES='{0} rutas copiadas', fr_FR='{0} chemins copiés', ja_JP='{0} 個のパスをコピーしました', ko_KR='경로 {0}개를 복사했습니다', ru_RU='Скопировано путей: {0}')
add('已剪切：{0}', zh_CN='已剪切：{0}', zh_TW='已剪下：{0}', en_US='Cut: {0}', de_DE='Ausgeschnitten: {0}', es_ES='Cortado: {0}', fr_FR='Coupé : {0}', ja_JP='切り取り: {0}', ko_KR='잘라냄: {0}', ru_RU='Вырезано: {0}')
add('已剪切 {0} 个项目', zh_CN='已剪切 {0} 个项目', zh_TW='已剪下 {0} 個項目', en_US='Cut {0} items', de_DE='{0} Elemente ausgeschnitten', es_ES='{0} elementos cortados', fr_FR='{0} éléments coupés', ja_JP='{0} 個の項目を切り取りました', ko_KR='{0}개 항목을 잘라냈습니다', ru_RU='Вырезано элементов: {0}')
add('无法剪切', zh_CN='无法剪切', zh_TW='無法剪下', en_US='Cannot cut', de_DE='Ausschneiden nicht möglich', es_ES='No se puede cortar', fr_FR='Coupe impossible', ja_JP='切り取れません', ko_KR='잘라낼 수 없습니다', ru_RU='Не удалось вырезать')
add('已复制：{0}', zh_CN='已复制：{0}', zh_TW='已複製：{0}', en_US='Copied: {0}', de_DE='Kopiert: {0}', es_ES='Copiado: {0}', fr_FR='Copié : {0}', ja_JP='コピー: {0}', ko_KR='복사함: {0}', ru_RU='Скопировано: {0}')
add('已复制 {0} 个项目', zh_CN='已复制 {0} 个项目', zh_TW='已複製 {0} 個項目', en_US='Copied {0} items', de_DE='{0} Elemente kopiert', es_ES='{0} elementos copiados', fr_FR='{0} éléments copiés', ja_JP='{0} 個の項目をコピーしました', ko_KR='{0}개 항목을 복사했습니다', ru_RU='Скопировано элементов: {0}')
add('无法复制', zh_CN='无法复制', zh_TW='無法複製', en_US='Cannot copy', de_DE='Kopieren nicht möglich', es_ES='No se puede copiar', fr_FR='Copie impossible', ja_JP='コピーできません', ko_KR='복사할 수 없습니다', ru_RU='Не удалось скопировать')
add('无法粘贴', zh_CN='无法粘贴', zh_TW='無法貼上', en_US='Cannot paste', de_DE='Einfügen nicht möglich', es_ES='No se puede pegar', fr_FR='Collage impossible', ja_JP='貼り付けできません', ko_KR='붙여넣을 수 없습니다', ru_RU='Не удалось вставить')
add('剪贴板中没有可粘贴的文件或文件夹。', zh_CN='剪贴板中没有可粘贴的文件或文件夹。', zh_TW='剪貼簿中沒有可貼上的檔案或資料夾。', en_US='No files or folders in the clipboard to paste.', de_DE='Keine Dateien oder Ordner in der Zwischenablage.', es_ES='No hay archivos o carpetas en el portapapeles.', fr_FR='Aucun fichier ou dossier dans le presse-papiers.', ja_JP='クリップボードに貼り付けるファイルやフォルダーがありません。', ko_KR='붙여넣을 파일이나 폴더가 클립보드에 없습니다.', ru_RU='В буфере обмена нет файлов или папок для вставки.')
add('正在粘贴...', zh_CN='正在粘贴...', zh_TW='正在貼上...', en_US='Pasting...', de_DE='Wird eingefügt...', es_ES='Pegando...', fr_FR='Collage en cours...', ja_JP='貼り付け中...', ko_KR='붙여넣는 중...', ru_RU='Вставка...')
add('粘贴失败', zh_CN='粘贴失败', zh_TW='貼上失敗', en_US='Paste failed', de_DE='Einfügen fehlgeschlagen', es_ES='Error al pegar', fr_FR='Échec du collage', ja_JP='貼り付けに失敗しました', ko_KR='붙여넣기 실패', ru_RU='Ошибка вставки')
add('移动', zh_CN='移动', zh_TW='移動', en_US='move', de_DE='Verschieben', es_ES='mover', fr_FR='déplacer', ja_JP='移動', ko_KR='이동', ru_RU='перемещение')
add('{0}了 {1} 个项目到 {2}', zh_CN='{0}了 {1} 个项目到 {2}', zh_TW='{0}了 {1} 個項目到 {2}', en_US='{0}d {1} items to {2}', de_DE='{0} von {1} Elementen nach {2}', es_ES='{0} {1} elementos a {2}', fr_FR='{0} {1} éléments vers {2}', ja_JP='{1} 個の項目を {2} に{0}しました', ko_KR='{1}개 항목을 {2}에 {0}했습니다', ru_RU='{0} элементов: {1} в {2}')
add('；{0} 个失败：{1}', zh_CN='；{0} 个失败：{1}', zh_TW='；{0} 個失敗：{1}', en_US='; {0} failed: {1}', de_DE='; {0} fehlgeschlagen: {1}', es_ES='; {0} fallidos: {1}', fr_FR='; {0} échecs : {1}', ja_JP='; {0} 件失敗: {1}', ko_KR='; {0}개 실패: {1}', ru_RU='; не удалось: {0}: {1}')
add('粘贴完成', zh_CN='粘贴完成', zh_TW='貼上完成', en_US='Paste complete', de_DE='Einfügen abgeschlossen', es_ES='Pegado completado', fr_FR='Collage terminé', ja_JP='貼り付け完了', ko_KR='붙여넣기 완료', ru_RU='Вставка завершена')
add('输入新名称', zh_CN='输入新名称', zh_TW='輸入新名稱', en_US='Enter a new name', de_DE='Neuen Namen eingeben', es_ES='Escriba un nombre nuevo', fr_FR='Saisissez un nouveau nom', ja_JP='新しい名前を入力', ko_KR='새 이름 입력', ru_RU='Введите новое имя')
add('重命名', zh_CN='重命名', zh_TW='重新命名', en_US='Rename', de_DE='Umbenennen', es_ES='Renombrar', fr_FR='Renommer', ja_JP='名前を変更', ko_KR='이름 바꾸기', ru_RU='Переименовать')
add('名称无效：不能为空，且不能包含 \\ / : * ? " < > | 等字符。', zh_CN='名称无效：不能为空，且不能包含 \\ / : * ? " < > | 等字符。', zh_TW='名稱無效：不可為空，且不可包含 \\ / : * ? " < > | 等字元。', en_US='Invalid name: cannot be empty or contain \\ / : * ? " < > | characters.', de_DE='Ungültiger Name: darf nicht leer sein oder \\ / : * ? " < > | enthalten.', es_ES='Nombre no válido: no puede estar vacío ni contener \\ / : * ? " < > |.', fr_FR='Nom invalide : ne peut être vide ni contenir \\ / : * ? " < > |.', ja_JP='名前が無効: 空にはできず、\\ / : * ? " < > | は使用できません。', ko_KR='이름이 유효하지 않습니다: 비워둘 수 없으며 \\ / : * ? " < > | 문자를 포함할 수 없습니다.', ru_RU='Недопустимое имя: не может быть пустым и содержать \\ / : * ? " < > |.')
add('已存在同名文件或文件夹。', zh_CN='已存在同名文件或文件夹。', zh_TW='已存在同名檔案或資料夾。', en_US='A file or folder with that name already exists.', de_DE='Eine Datei oder ein Ordner mit diesem Namen existiert bereits.', es_ES='Ya existe un archivo o carpeta con ese nombre.', fr_FR='Un fichier ou dossier portant ce nom existe déjà.', ja_JP='同じ名前のファイルまたはフォルダーが既に存在します。', ko_KR='같은 이름의 파일이나 폴더가 이미 있습니다.', ru_RU='Файл или папка с таким именем уже существует.')
add('重命名完成', zh_CN='重命名完成', zh_TW='重新命名完成', en_US='Rename complete', de_DE='Umbenennung abgeschlossen', es_ES='Cambio de nombre completado', fr_FR='Renommage terminé', ja_JP='名前の変更が完了しました', ko_KR='이름 바꾸기 완료', ru_RU='Переименование завершено')
add('已将“{0}”重命名为“{1}”', zh_CN='已将“{0}”重命名为“{1}”', zh_TW='已將「{0}」重新命名為「{1}」', en_US='Renamed “{0}” to “{1}”', de_DE='„{0}“ zu „{1}“ umbenannt', es_ES='Se renombró «{0}» a «{1}»', fr_FR='Renommé « {0} » en « {1} »', ja_JP='「{0}」を「{1}」に名前を変更しました', ko_KR='“{0}”을 “{1}”로 이름을 바꿨습니다', ru_RU='«{0}» переименовано в «{1}»')
add('重命名失败', zh_CN='重命名失败', zh_TW='重新命名失敗', en_US='Rename failed', de_DE='Umbenennung fehlgeschlagen', es_ES='Error al renombrar', fr_FR='Échec du renommage', ja_JP='名前の変更に失敗しました', ko_KR='이름 바꾸기 실패', ru_RU='Ошибка переименования')
add('确定要将“{0}”移到回收站吗？', zh_CN='确定要将“{0}”移到回收站吗？', zh_TW='確定要將「{0}」移到資源回收筒嗎？', en_US='Move “{0}” to the Recycle Bin?', de_DE='„{0}“ in den Papierkorb verschieben?', es_ES='¿Mover «{0}» a la papelera?', fr_FR='Déplacer « {0} » vers la Corbeille ?', ja_JP='「{0}」をごみ箱に移動しますか？', ko_KR='“{0}”을 휴지통으로 이동할까요?', ru_RU='Переместить «{0}» в корзину?')
add('确定要将选中的 {0} 个项目移到回收站吗？', zh_CN='确定要将选中的 {0} 个项目移到回收站吗？', zh_TW='確定要將選取的 {0} 個項目移到資源回收筒嗎？', en_US='Move the {0} selected items to the Recycle Bin?', de_DE='{0} ausgewählte Elemente in den Papierkorb verschieben?', es_ES='¿Mover {0} elementos seleccionados a la papelera?', fr_FR='Déplacer les {0} éléments sélectionnés vers la Corbeille ?', ja_JP='選択中の {0} 項目をごみ箱に移動しますか？', ko_KR='선택한 {0}개 항목을 휴지통으로 이동할까요?', ru_RU='Переместить выбранные элементы ({0}) в корзину?')
add('… 等共 {0} 项', zh_CN='… 等共 {0} 项', zh_TW='… 等共 {0} 項', en_US='… {0} items in total', de_DE='… insgesamt {0} Elemente', es_ES='… {0} elementos en total', fr_FR='… {0} éléments au total', ja_JP='… 計 {0} 項目', ko_KR='… 총 {0}개', ru_RU='… всего {0} элементов')
add('未能删除任何项目', zh_CN='未能删除任何项目', zh_TW='未能刪除任何項目', en_US='No items were deleted', de_DE='Es wurden keine Elemente gelöscht', es_ES='No se eliminaron elementos', fr_FR='Aucun élément supprimé', ja_JP='項目を削除できませんでした', ko_KR='삭제된 항목이 없습니다', ru_RU='Ни один элемент не удалён')
add('已将“{0}”移到回收站', zh_CN='已将“{0}”移到回收站', zh_TW='已將「{0}」移到資源回收筒', en_US='Moved “{0}” to the Recycle Bin', de_DE='„{0}“ in den Papierkorb verschoben', es_ES='Se movió «{0}» a la papelera', fr_FR='« {0} » déplacé vers la Corbeille', ja_JP='「{0}」をごみ箱に移動しました', ko_KR='“{0}”을 휴지통으로 이동했습니다', ru_RU='«{0}» перемещено в корзину')
add('已将 {0} 个项目移到回收站', zh_CN='已将 {0} 个项目移到回收站', zh_TW='已將 {0} 個項目移到資源回收筒', en_US='Moved {0} items to the Recycle Bin', de_DE='{0} Elemente in den Papierkorb verschoben', es_ES='Se movieron {0} elementos a la papelera', fr_FR='{0} éléments déplacés vers la Corbeille', ja_JP='{0} 個の項目をごみ箱に移動しました', ko_KR='{0}개 항목을 휴지통으로 이동했습니다', ru_RU='Перемещено элементов в корзину: {0}')
add('已删除', zh_CN='已删除', zh_TW='已刪除', en_US='Deleted', de_DE='Gelöscht', es_ES='Eliminado', fr_FR='Supprimé', ja_JP='削除しました', ko_KR='삭제했습니다', ru_RU='Удалено')
add('删除失败', zh_CN='删除失败', zh_TW='刪除失敗', en_US='Delete failed', de_DE='Löschen fehlgeschlagen', es_ES='Error al eliminar', fr_FR='Échec de la suppression', ja_JP='削除に失敗しました', ko_KR='삭제 실패', ru_RU='Ошибка удаления')

# ---------- 其它 ----------
add('设置与导出', zh_CN='设置与导出', zh_TW='設定與匯出', en_US='Settings and export', de_DE='Einstellungen und Export', es_ES='Ajustes y exportación', fr_FR='Paramètres et export', ja_JP='設定とエクスポート', ko_KR='설정 및 내보내기', ru_RU='Настройки и экспорт')


def esc(s):
    return html.escape(s, quote=False)

def build(code):
    disp = LANGS[code]
    lines = ['<?xml version="1.0" encoding="utf-8"?>', '<!DOCTYPE TS>',
             f'<TS version="2.1" displayName="{esc(disp)}" language="{code}">',
             '<context>', '    <name>DiskMap</name>']
    for key in T:
        trans = T[key].get(code) or key
        lines.append(f'    <message><source>{esc(key)}</source><translation>{esc(trans)}</translation></message>')
    lines += ['</context>', '</TS>', '']
    return '\n'.join(lines)

for code in LANGS:
    path = os.path.join(HERE, f'{code}.ts')
    with open(path, 'w', encoding='utf-8') as f:
        f.write(build(code))
    print(code, len(T), 'entries')
