// X23Tray — значок в трее для мышей EWEADN X23 (X23 Pro: донгл 04F3:026F, кабель 04F3:026E;
// остальные модели ищутся как в веб-утилите — любой Elan 04F3 с интерфейсом mi_01 и коллекциями COL03/COL04).
// Протокол взят из официальной веб-утилиты hub.eweadn.cn:
//   статус  — входной отчёт 4 на коллекции COL03 (запрашивается чтением feature-отчёта 5 на COL04);
//   команды — feature-отчёт 6 на COL04: [cmd, seq, 1, checksum, данные..., паддинг], подтверждение — feature 6, байт 1 == 1.
// Собирается встроенным компилятором .NET Framework (C# 5), см. build.cmd.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace X23Tray
{
    static class Native
    {
        public static readonly Guid HidGuid = new Guid("4d1e55b2-f16f-11cf-88cb-001111000030");

        [StructLayout(LayoutKind.Sequential)]
        public struct SP_DEVICE_INTERFACE_DATA { public int cbSize; public Guid InterfaceClassGuid; public int Flags; public IntPtr Reserved; }

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr SetupDiGetClassDevs(ref Guid g, IntPtr enumerator, IntPtr parent, int flags);
        [DllImport("setupapi.dll", SetLastError = true)]
        public static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr devInfo, ref Guid g, int index, ref SP_DEVICE_INTERFACE_DATA data);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set, ref SP_DEVICE_INTERFACE_DATA data, IntPtr detail, int size, out int required, IntPtr devInfo);
        [DllImport("setupapi.dll")]
        public static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr sa, uint creation, uint flags, IntPtr template);
        [DllImport("hid.dll", SetLastError = true)]
        public static extern bool HidD_GetFeature(SafeFileHandle h, byte[] buf, int len);
        [DllImport("hid.dll", SetLastError = true)]
        public static extern bool HidD_SetFeature(SafeFileHandle h, byte[] buf, int len);
        [DllImport("user32.dll")]
        public static extern bool DestroyIcon(IntPtr h);

        [StructLayout(LayoutKind.Sequential)]
        struct HIDP_CAPS
        {
            public ushort Usage, UsagePage, InputReportByteLength, OutputReportByteLength, FeatureReportByteLength;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)] public ushort[] Reserved;
            public ushort NumberLinkCollectionNodes, NumberInputButtonCaps, NumberInputValueCaps, NumberInputDataIndices,
                NumberOutputButtonCaps, NumberOutputValueCaps, NumberOutputDataIndices,
                NumberFeatureButtonCaps, NumberFeatureValueCaps, NumberFeatureDataIndices;
        }
        [DllImport("hid.dll")]
        static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr data);
        [DllImport("hid.dll")]
        static extern bool HidD_FreePreparsedData(IntPtr data);
        [DllImport("hid.dll")]
        static extern int HidP_GetCaps(IntPtr data, out HIDP_CAPS caps);

        // Страница использования и длины входного и feature-отчётов коллекции (открывается без прав на чтение).
        public static bool Caps(string path, out int page, out int inLen, out int featLen)
        {
            page = inLen = featLen = 0;
            using (var h = CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
            {
                IntPtr pp;
                if (h.IsInvalid || !HidD_GetPreparsedData(h, out pp)) return false;
                try
                {
                    HIDP_CAPS c;
                    if (HidP_GetCaps(pp, out c) != 0x00110000) return false; // HIDP_STATUS_SUCCESS
                    page = c.UsagePage; inLen = c.InputReportByteLength; featLen = c.FeatureReportByteLength;
                    return true;
                }
                finally { HidD_FreePreparsedData(pp); }
            }
        }

        public static List<string> HidPaths()
        {
            var list = new List<string>();
            Guid g = HidGuid;
            IntPtr set = SetupDiGetClassDevs(ref g, IntPtr.Zero, IntPtr.Zero, 0x12); // PRESENT | DEVICEINTERFACE
            if (set == new IntPtr(-1)) return list;
            try
            {
                var data = new SP_DEVICE_INTERFACE_DATA();
                data.cbSize = Marshal.SizeOf(data);
                for (int i = 0; SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref g, i, ref data); i++)
                {
                    int req;
                    SetupDiGetDeviceInterfaceDetail(set, ref data, IntPtr.Zero, 0, out req, IntPtr.Zero);
                    IntPtr buf = Marshal.AllocHGlobal(req);
                    try
                    {
                        Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 6);
                        if (SetupDiGetDeviceInterfaceDetail(set, ref data, buf, req, out req, IntPtr.Zero))
                            list.Add(Marshal.PtrToStringUni(new IntPtr(buf.ToInt64() + 4)));
                    }
                    finally { Marshal.FreeHGlobal(buf); }
                }
            }
            finally { SetupDiDestroyDeviceInfoList(set); }
            return list;
        }
    }

    // Строки интерфейса: ключ → текст для каждого языка из Codes, в том же порядке.
    // Язык по умолчанию — язык Windows; выбор запоминается в settings.ini (lang=).
    static class L
    {
        public static readonly string[] Codes = { "ru", "en", "zh", "de", "es", "fr", "it" };
        public static readonly string[] Names = { "Русский", "English (US)", "中文", "Deutsch", "Español", "Français", "Italiano" };
        public static string Code = "ru";

        static readonly Dictionary<string, string[]> S = new Dictionary<string, string[]> {
        //                                            ru, en, zh, de, es, fr, it
            { "tip.nodongle", new[] { "X23: мышь не найдена", "X23: mouse not found", "X23：未找到鼠标", "X23: Maus nicht gefunden", "X23: ratón no encontrado", "X23 : souris introuvable", "X23: mouse non trovato" } },
            { "tip.btconnecting", new[] { "X23: подключение по Bluetooth…", "X23: connecting over Bluetooth…", "X23：正在通过蓝牙连接…", "X23: Verbindung über Bluetooth…", "X23: conectando por Bluetooth…", "X23 : connexion Bluetooth…", "X23: connessione Bluetooth…" } },
            { "tip.wait", new[] { "X23: жду ответа мыши", "X23: waiting for the mouse", "X23：等待鼠标响应", "X23: warte auf die Maus", "X23: esperando al ratón", "X23 : en attente de la souris", "X23: in attesa del mouse" } },
            { "tip.offline", new[] { "X23: мышь не на связи (спит или выключена)", "X23: mouse offline (asleep or switched off)", "X23：鼠标未连接（休眠或已关机）", "X23: Maus offline (schläft oder ist aus)", "X23: ratón sin conexión (suspendido o apagado)", "X23 : souris hors ligne (en veille ou éteinte)", "X23: mouse offline (in sospensione o spento)" } },
            { "tip.status", new[] { "X23: {0} · {3}\n{1} · {2}", "X23: {0} · {3}\n{1} · {2}", "X23：{0} · {3}\n{1} · {2}", "X23: {0} · {3}\n{1} · {2}", "X23: {0} · {3}\n{1} · {2}", "X23 : {0} · {3}\n{1} · {2}", "X23: {0} · {3}\n{1} · {2}" } },
            { "battery.charging", new[] { "заряжается", "charging", "充电中", "lädt", "cargando", "en charge", "in carica" } },
            { "battery.full", new[] { "заряжена, 100%", "charged, 100%", "已充满 100%", "voll geladen, 100 %", "cargada, 100 %", "chargée, 100 %", "carica completa, 100%" } },
            { "dpi.level", new[] { "{0} (ступень {1})", "{0} (step {1})", "{0}（第 {1} 档）", "{0} (Stufe {1})", "{0} (nivel {1})", "{0} (niveau {1})", "{0} (livello {1})" } },
            { "menu.nodongle", new[] { "Мышь не найдена (нет донгла, кабеля или Bluetooth)", "Mouse not found (no dongle, cable or Bluetooth)", "未找到鼠标（无接收器、有线或蓝牙连接）", "Maus nicht gefunden (kein Dongle, Kabel oder Bluetooth)", "Ratón no encontrado (sin receptor, cable ni Bluetooth)", "Souris introuvable (ni dongle, ni câble, ni Bluetooth)", "Mouse non trovato (nessun dongle, cavo o Bluetooth)" } },
            { "menu.wait", new[] { "Жду ответа мыши…", "Waiting for the mouse…", "等待鼠标响应…", "Warte auf die Maus…", "Esperando al ratón…", "En attente de la souris…", "In attesa del mouse…" } },
            { "menu.offline", new[] { "Мышь не на связи (спит или выключена)", "Mouse offline (asleep or switched off)", "鼠标未连接（休眠或已关机）", "Maus offline (schläft oder ist aus)", "Ratón sin conexión (suspendido o apagado)", "Souris hors ligne (en veille ou éteinte)", "Mouse offline (in sospensione o spento)" } },
            { "menu.battery", new[] { "Заряд: {0}", "Battery: {0}", "电量：{0}", "Akku: {0}", "Batería: {0}", "Batterie : {0}", "Batteria: {0}" } },
            { "menu.link", new[] { "Подключение: {0}", "Connection: {0}", "连接：{0}", "Verbindung: {0}", "Conexión: {0}", "Connexion : {0}", "Connessione: {0}" } },
            { "link.cable", new[] { "кабель", "cable", "有线", "Kabel", "cable", "câble", "cavo" } },
            { "link.bt", new[] { "Bluetooth", "Bluetooth", "蓝牙", "Bluetooth", "Bluetooth", "Bluetooth", "Bluetooth" } },
            { "link.24", new[] { "2.4 ГГц", "2.4 GHz", "2.4 GHz", "2,4 GHz", "2,4 GHz", "2,4 GHz", "2,4 GHz" } },
            { "menu.now", new[] { "Сейчас: {0}", "Now: {0}", "当前：{0}", "Aktuell: {0}", "Ahora: {0}", "Actuel : {0}", "Attuale: {0}" } },
            { "menu.rate", new[] { "Опрос: {0}", "Polling: {0}", "回报率：{0}", "Abfrage: {0}", "Sondeo: {0}", "Interrogation : {0}", "Polling: {0}" } },
            { "menu.dpi", new[] { "Ступень DPI", "DPI step", "DPI 档位", "DPI-Stufe", "Nivel de DPI", "Niveau de DPI", "Livello DPI" } },
            { "menu.dpiedit", new[] { "Изменить таблицу DPI…", "Edit the DPI table…", "编辑 DPI 档位表…", "DPI-Tabelle bearbeiten…", "Editar la tabla de DPI…", "Modifier la table de DPI…", "Modifica la tabella DPI…" } },
            { "menu.ratemenu", new[] { "Частота опроса", "Polling rate", "回报率", "Abfragerate", "Frecuencia de sondeo", "Fréquence d'interrogation", "Frequenza di polling" } },
            { "menu.web", new[] { "Остальные настройки — веб-утилита EWEADN…", "Other settings — EWEADN web utility…", "其他设置 — EWEADN 网页工具…", "Weitere Einstellungen — EWEADN-Webtool…", "Más ajustes: utilidad web de EWEADN…", "Autres réglages — utilitaire web EWEADN…", "Altre impostazioni: utility web EWEADN…" } },
            { "menu.refresh", new[] { "Обновить", "Refresh", "刷新", "Aktualisieren", "Actualizar", "Actualiser", "Aggiorna" } },
            { "menu.autostart", new[] { "Запускать при входе в Windows", "Run at Windows sign-in", "登录 Windows 时启动", "Beim Windows-Start starten", "Iniciar al entrar en Windows", "Lancer à l'ouverture de Windows", "Avvia all'accesso a Windows" } },
            { "menu.opensettings", new[] { "Открыть файл настроек", "Open the settings file", "打开设置文件", "Einstellungsdatei öffnen", "Abrir el archivo de ajustes", "Ouvrir le fichier de réglages", "Apri il file delle impostazioni" } },
            { "menu.lang", new[] { "Язык", "Language", "语言", "Sprache", "Idioma", "Langue", "Lingua" } },
            { "menu.system", new[] { "Как в системе", "System default", "跟随系统", "Wie Windows", "Como el sistema", "Comme le système", "Come il sistema" } },
            { "menu.exit", new[] { "Выход", "Exit", "退出", "Beenden", "Salir", "Quitter", "Esci" } },
            { "rate.hz", new[] { "{0} Гц", "{0} Hz", "{0} Hz", "{0} Hz", "{0} Hz", "{0} Hz", "{0} Hz" } },
            { "rate.code", new[] { "код {0}", "code {0}", "代码 {0}", "Code {0}", "código {0}", "code {0}", "codice {0}" } },
            { "balloon.low", new[] { "Заряд мыши: {0}%. Пора поставить на зарядку.", "Mouse battery: {0}%. Time to charge.", "鼠标电量：{0}%，该充电了。", "Maus-Akku: {0} %. Zeit zum Laden.", "Batería del ratón: {0} %. Es hora de cargar.", "Batterie de la souris : {0} %. Il est temps de charger.", "Batteria del mouse: {0}%. È ora di caricare." } },
            { "balloon.nack", new[] { "Мышь не подтвердила: {0}", "The mouse did not confirm: {0}", "鼠标未确认：{0}", "Maus hat nicht bestätigt: {0}", "El ratón no confirmó: {0}", "La souris n'a pas confirmé : {0}", "Il mouse non ha confermato: {0}" } },
            { "what.rate", new[] { "частота опроса {0}", "polling rate {0}", "回报率 {0}", "Abfragerate {0}", "frecuencia de sondeo {0}", "fréquence d'interrogation {0}", "frequenza di polling {0}" } },
            { "ini.dpi", new[] { "# Ступени DPI через запятую (1–8 значений). Мышь хранит только номер ступени; таблица целиком\n# отправляется в мышь при выборе ступени и должна совпадать с веб-утилитой.",
                                    "# DPI steps, comma-separated (1–8 values). The mouse keeps only the step number; the whole\n# table is sent to the mouse on selection and must match the EWEADN web utility.",
                                    "# DPI 档位，用逗号分隔（1–8 个值）。鼠标只保存档位编号；选择档位时整张表会发送到鼠标，\n# 且必须与 EWEADN 网页工具中的设置一致。",
                                    "# DPI-Stufen, durch Komma getrennt (1–8 Werte). Die Maus speichert nur die Stufennummer;\n# die ganze Tabelle wird bei Auswahl an die Maus gesendet und muss zum EWEADN-Webtool passen.",
                                    "# Niveles de DPI separados por comas (1–8 valores). El ratón solo guarda el número de nivel;\n# la tabla completa se envía al ratón al elegir un nivel y debe coincidir con la utilidad web.",
                                    "# Niveaux de DPI séparés par des virgules (1 à 8 valeurs). La souris ne garde que le numéro de\n# niveau ; la table entière lui est envoyée au choix d'un niveau et doit correspondre à l'utilitaire web.",
                                    "# Livelli DPI separati da virgole (1–8 valori). Il mouse memorizza solo il numero di livello;\n# l'intera tabella viene inviata al mouse alla selezione e deve corrispondere all'utility web." } },
            { "menu.updates", new[] { "Обновления", "Updates", "更新", "Updates", "Actualizaciones", "Mises à jour", "Aggiornamenti" } },
            { "menu.checknow", new[] { "Проверить сейчас", "Check now", "立即检查", "Jetzt prüfen", "Comprobar ahora", "Vérifier maintenant", "Controlla ora" } },
            { "menu.autoupdate", new[] { "Проверять автоматически", "Check automatically", "自动检查", "Automatisch prüfen", "Comprobar automáticamente", "Vérifier automatiquement", "Controlla automaticamente" } },
            { "menu.version", new[] { "Установлена версия {0}", "Installed version {0}", "当前版本 {0}", "Installierte Version {0}", "Versión instalada {0}", "Version installée {0}", "Versione installata {0}" } },
            { "menu.releases", new[] { "Страница выпусков…", "Releases page…", "发布页面…", "Release-Seite…", "Página de versiones…", "Page des versions…", "Pagina delle versioni…" } },
            { "menu.install", new[] { "Установить версию {0}", "Install version {0}", "安装版本 {0}", "Version {0} installieren", "Instalar la versión {0}", "Installer la version {0}", "Installa la versione {0}" } },
            { "balloon.update", new[] { "Вышла версия {0}. Нажмите, чтобы установить.", "Version {0} is out. Click to install.", "新版本 {0} 已发布，点击安装。", "Version {0} ist erschienen. Zum Installieren klicken.", "Ya está disponible la versión {0}. Haz clic para instalarla.", "La version {0} est disponible. Cliquez pour l'installer.", "È disponibile la versione {0}. Fai clic per installarla." } },
            { "balloon.latest", new[] { "У вас последняя версия ({0}).", "You have the latest version ({0}).", "已是最新版本（{0}）。", "Sie haben die neueste Version ({0}).", "Tienes la última versión ({0}).", "Vous avez la dernière version ({0}).", "Hai l'ultima versione ({0})." } },
            { "balloon.checkfail", new[] { "Не удалось проверить обновления: нет связи с GitHub.", "Could not check for updates: GitHub is unreachable.", "无法检查更新：无法连接 GitHub。", "Update-Prüfung fehlgeschlagen: GitHub nicht erreichbar.", "No se pudieron buscar actualizaciones: GitHub no responde.", "Impossible de vérifier les mises à jour : GitHub injoignable.", "Impossibile controllare gli aggiornamenti: GitHub non raggiungibile." } },
            { "balloon.downloading", new[] { "Скачиваю версию {0}…", "Downloading version {0}…", "正在下载版本 {0}…", "Lade Version {0} herunter…", "Descargando la versión {0}…", "Téléchargement de la version {0}…", "Download della versione {0}…" } },
            { "balloon.installfail", new[] { "Не удалось установить обновление ({0}). Открываю страницу выпуска.", "Could not install the update ({0}). Opening the release page.", "无法安装更新（{0}），正在打开发布页面。", "Update konnte nicht installiert werden ({0}). Die Release-Seite wird geöffnet.", "No se pudo instalar la actualización ({0}). Abriendo la página de la versión.", "Impossible d'installer la mise à jour ({0}). Ouverture de la page de la version.", "Impossibile installare l'aggiornamento ({0}). Apro la pagina della versione." } },
            { "balloon.updated", new[] { "X23Tray обновлён до версии {0}.", "X23Tray updated to version {0}.", "X23Tray 已更新到版本 {0}。", "X23Tray wurde auf Version {0} aktualisiert.", "X23Tray se actualizó a la versión {0}.", "X23Tray a été mis à jour vers la version {0}.", "X23Tray è stato aggiornato alla versione {0}." } },
            { "ini.updates", new[] { "# Проверять обновления на GitHub раз в 6 часов: 1 — да, 0 — нет", "# Check GitHub for updates every 6 hours: 1 — yes, 0 — no", "# 每 6 小时在 GitHub 检查更新：1 — 是，0 — 否", "# Alle 6 Stunden auf GitHub nach Updates suchen: 1 – ja, 0 – nein", "# Buscar actualizaciones en GitHub cada 6 horas: 1 = sí, 0 = no", "# Chercher des mises à jour sur GitHub toutes les 6 heures : 1 = oui, 0 = non", "# Cerca aggiornamenti su GitHub ogni 6 ore: 1 = sì, 0 = no" } },
            { "ini.low", new[] { "# Предупреждать, когда заряд ниже, %", "# Warn when the battery is below, %", "# 电量低于此值时提醒，%", "# Warnen, wenn der Akku unter diesem Wert liegt, %", "# Avisar cuando la batería esté por debajo, %", "# Prévenir quand la batterie est sous, %", "# Avvisa quando la batteria è sotto, %" } },
            { "ini.lang", new[] { "# Язык интерфейса: ru, en, zh, de, es, fr, it; пусто — язык Windows", "# UI language: ru, en, zh, de, es, fr, it; empty — Windows language", "# 界面语言：ru、en、zh、de、es、fr、it；留空则跟随 Windows 语言", "# Sprache: ru, en, zh, de, es, fr, it; leer – wie Windows", "# Idioma: ru, en, zh, de, es, fr, it; vacío: el de Windows", "# Langue : ru, en, zh, de, es, fr, it ; vide : celle de Windows", "# Lingua: ru, en, zh, de, es, fr, it; vuoto: quella di Windows" } },
        };

        public static int KeyCount { get { return S.Count; } }
        public static IEnumerable<string> Keys { get { return S.Keys; } }
        public static int Width(string key) { string[] v; return S.TryGetValue(key, out v) ? v.Length : 0; }

        public static bool IsKnown(string code) { return code != null && Array.IndexOf(Codes, code) >= 0; }

        // Язык Windows; всё незнакомое — английский.
        public static string Auto()
        {
            string n = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.ToLowerInvariant();
            return IsKnown(n) ? n : "en";
        }

        public static string T(string key, params object[] args)
        {
            string[] v;
            string s = S.TryGetValue(key, out v) ? v[Math.Max(0, Array.IndexOf(Codes, Code))] : key;
            return args.Length == 0 ? s : string.Format(s, args);
        }
    }

    // Как мышь подключена. Так же решает веб-утилита EWEADN: PID 026F — донгл 2,4 ГГц, 026E — кабель,
    // остальное — Bluetooth; здесь Bluetooth вдобавок узнаётся по пути устройства.
    enum Link { Dongle, Cable, Bluetooth }

    class MouseStatus
    {
        public int LinkStatus, Level, ReportRate, Battery, BatteryStatus, MaxReportRate, SensorType;
        public Link Link;
        public DateTime When;
    }

    // Работа с устройством. Все команды идут под замком; чтение статуса — в своём потоке.
    class Mouse : IDisposable
    {
        const int ReportLen = 32; // наименьшая длина служебных отчётов с ID; у донгла 32 и 32, у кабеля 32 и 136
        int inLen = ReportLen, featLen = ReportLen; // настоящие длины — из HID-описания устройства
        SafeFileHandle input, feature;
        FileStream inputStream;
        Thread reader;
        readonly object cmdLock = new object();
        int seq = 1;
        volatile bool disposed;

        public Link Link { get; private set; }
        public ushort Pid { get; private set; }
        public MouseStatus Probed { get; private set; } // статус, полученный при выборе устройства
        public event Action<MouseStatus> StatusReceived;
        public event Action Lost;

        // Найденное устройство: коллекция для входного отчёта 4 (статус) и для feature-отчётов 5/6 (команды).
        public class Candidate { public string Input, Feature; public ushort Pid; public Link Link; public int InLen, FeatLen; }

        // Все подходящие устройства в порядке предпочтения: кабель, донгл, Bluetooth.
        //  USB — любая мышь EWEADN на Elan (VID 04F3) с интерфейсом mi_01, как ищет веб-утилита;
        //  Bluetooth — HID-устройство Elan с GUID HID-сервиса Bluetooth (классический 1124 или BLE 1812) в пути.
        //  Нужные коллекции узнаются по HID-описанию, а не по номерам: страница 0x0A, входной отчёт от 32 байт
        //  (статус) и feature-отчёт от 32 байт (команды). У донгла это COL03/COL04, у кабеля — COL04/COL05 (feature 136 байт).
        public static List<Candidate> Candidates()
        {
            var found = new Dictionary<string, Candidate>();
            foreach (string p in Native.HidPaths())
            {
                string l = p.ToLowerInvariant();
                bool bt = l.Contains("{00001124-") || l.Contains("{00001812-");
                int at = bt ? Math.Max(l.IndexOf("vid&000204f3_pid&"), l.IndexOf("vid&0204f3_pid&")) : l.IndexOf("vid_04f3&pid_");
                if (at < 0) continue;
                if (!bt && !l.Contains("&mi_01")) continue;
                int page, inLen, featLen;
                if (!Native.Caps(p, out page, out inLen, out featLen) || page != 0x0A) continue;
                bool isInput = inLen >= ReportLen, isFeature = featLen >= ReportLen;
                if (!isInput && !isFeature) continue;
                // Коллекции одного устройства различаются только номером коллекции и последним числом экземпляра.
                string key = System.Text.RegularExpressions.Regex.Replace(l, @"&col[0-9a-f]+|&[0-9a-f]+#\{4d1e55b2.*$", "");
                Candidate c;
                if (!found.TryGetValue(key, out c))
                {
                    ushort pid = ParsePid(l, l.IndexOf("pid", at) + 4);
                    found[key] = c = new Candidate { Pid = pid, Link = bt ? Link.Bluetooth : pid == 0x026E ? Link.Cable : Link.Dongle };
                }
                if (isInput && c.Input == null) { c.Input = p; c.InLen = inLen; }
                if (isFeature && c.Feature == null) { c.Feature = p; c.FeatLen = featLen; }
            }
            var list = new List<Candidate>();
            foreach (var c in found.Values) if (c.Input != null && c.Feature != null) list.Add(c);
            list.Sort((a, b) => RankOf(a.Link).CompareTo(RankOf(b.Link)));
            return list;
        }

        static int RankOf(Link k) { return k == Link.Cable ? 0 : k == Link.Dongle ? 1 : 2; }

        // Если подходящих устройств несколько (например, донгл в порту, а мышь по кабелю или по Bluetooth),
        // берём первое, у которого мышь на связи; если никто не на связи — первое по порядку.
        public static Mouse Open()
        {
            var list = Candidates();
            if (list.Count == 0) return null;
            if (list.Count == 1) return Open(list[0]);
            Mouse first = null;
            foreach (var c in list)
            {
                var m = Open(c);
                if (m == null) continue;
                if (m.Answers()) { if (first != null) first.Dispose(); return m; }
                // Никто не ответил, но есть Bluetooth: Windows показывает его, только пока мышь подключена по нему,
                // а связь по BLE начинает отвечать не сразу (до ~10 с). Берём его — TrayApp будет переоткрывать
                // его, пока не ответит: устройство, открытое слишком рано, так и не отвечает.
                if (first == null) first = m;
                else if (m.Link == Link.Bluetooth && first.Link != Link.Bluetooth) { first.Dispose(); first = m; }
                else m.Dispose();
            }
            return first;
        }

        // Открывает устройство, только если мышь отвечает через него и она на связи.
        public static Mouse TryOpen(Candidate c)
        {
            var m = Open(c);
            if (m == null || m.Answers()) return m;
            m.Dispose();
            return null;
        }

        bool Answers()
        {
            int link = -1;
            var got = new ManualResetEvent(false);
            Action<MouseStatus> h = s => { link = s.LinkStatus; Probed = s; got.Set(); };
            StatusReceived += h;
            // По Bluetooth (BLE) ответ на запрос статуса приходит примерно через 3 секунды.
            if (RequestStatus()) got.WaitOne(Link == Link.Bluetooth ? 4000 : 600);
            StatusReceived -= h;
            return link > 0;
        }

        static Mouse Open(Candidate c)
        {
            var m = new Mouse();
            m.Pid = c.Pid;
            m.Link = c.Link;
            m.inLen = c.InLen; m.featLen = c.FeatLen;
            m.input = Native.CreateFile(c.Input, 0xC0000000, 3, IntPtr.Zero, 3, 0x40000000, IntPtr.Zero);
            m.feature = Native.CreateFile(c.Feature, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
            if (m.input.IsInvalid || m.feature.IsInvalid) { m.Dispose(); return null; }
            m.inputStream = new FileStream(m.input, FileAccess.ReadWrite, m.inLen, true);
            m.reader = new Thread(m.ReadLoop) { IsBackground = true, Name = "X23 reader" };
            m.reader.Start();
            return m;
        }

        static ushort ParsePid(string path, int start)
        {
            ushort v = 0;
            for (int i = start; i < path.Length && i < start + 4; i++)
            {
                int d = path[i] >= '0' && path[i] <= '9' ? path[i] - '0' : path[i] >= 'a' && path[i] <= 'f' ? path[i] - 'a' + 10 : -1;
                if (d < 0) break;
                v = (ushort)(v * 16 + d);
            }
            return v;
        }

        void ReadLoop()
        {
            var buf = new byte[inLen];
            try
            {
                while (!disposed)
                {
                    int n = inputStream.Read(buf, 0, buf.Length);
                    if (n <= 0) break;
                    // Правдоподобный статус: у чужих 04F3-устройств отчёт 4 может значить другое,
                    // поэтому заведомо невозможные заряд и номер ступени не принимаем.
                    if (buf[0] == 4 && n >= 10 && buf[4] <= 100 && buf[2] <= 15)
                    {
                        var s = new MouseStatus
                        {
                            LinkStatus = buf[1], Level = buf[2], ReportRate = buf[3], Battery = buf[4],
                            BatteryStatus = buf[5], MaxReportRate = buf[8], SensorType = buf[9],
                            Link = Link, When = DateTime.Now
                        };
                        var h = StatusReceived; if (h != null) h(s);
                    }
                }
            }
            catch (Exception) { }
            if (!disposed) { var h = Lost; if (h != null) h(); }
        }

        // Просит мышь прислать статус (входной отчёт 4).
        public bool RequestStatus()
        {
            lock (cmdLock)
            {
                var f = new byte[featLen]; f[0] = 5;
                return Native.HidD_GetFeature(feature, f, f.Length);
            }
        }

        // Собирает и отправляет команду так же, как веб-утилита: 31 байт + контрольная сумма на позиции 3.
        // Последний байт после вставки суммы — паддинг, он не влезает в 32-байтовый отчёт и отбрасывается.
        public bool Send(byte cmd, byte[] payload, byte pad) { return SendWithAxis(cmd, 1, payload, pad); }

        // Третий байт почти у всех команд равен 1; у команды DPI это ось: 2 — X, 18 — Y.
        public bool SendWithAxis(byte cmd, byte third, byte[] payload, byte pad)
        {
            lock (cmdLock)
            {
                var b = new List<byte>();
                b.Add(cmd); b.Add((byte)seq); b.Add(third);
                seq = (seq + 1) % 256;
                b.AddRange(payload);
                while (b.Count < 31) b.Add(pad);
                int sum = 6;
                for (int i = 0; i < b.Count; i++) if (i != 3) sum += b[i];
                b.Insert(3, (byte)(sum & 255));

                var report = new byte[featLen]; // команда — 32 байта, остаток (у кабеля) нулями
                report[0] = 6;
                for (int i = 0; i < ReportLen - 1; i++) report[i + 1] = b[i];

                for (int attempt = 0; attempt < 3; attempt++)
                {
                    Thread.Sleep(100 + attempt * 50);
                    Native.HidD_SetFeature(feature, report, report.Length);
                    Thread.Sleep(60);
                    var ack = new byte[featLen]; ack[0] = 6;
                    if (Native.HidD_GetFeature(feature, ack, ack.Length) && ack[1] == 1) return true;
                }
                return false;
            }
        }

        public void Dispose()
        {
            disposed = true;
            try { if (inputStream != null) inputStream.Dispose(); } catch { }
            try { if (input != null) input.Dispose(); } catch { }
            try { if (feature != null) feature.Dispose(); } catch { }
        }
    }

    // Обновление с GitHub: последний выпуск akdengi/X23Tray, файл X23Tray.exe из него.
    // Скачанный файл проверяется (SHA-256 из GitHub, имя и версия сборки), затем подменяет работающий exe:
    // старый переименовывается в .old (Windows это разрешает), новый встаёт на его место и запускается с --updated.
    class Release { public Version Version; public string Page, ExeUrl, Sha256; }

    static class Updater
    {
        const string Repo = "akdengi/X23Tray", AssetName = "X23Tray.exe";
        public const string ReleasesPage = "https://github.com/" + Repo + "/releases/latest";

        public static Version Current { get { return Norm(System.Reflection.Assembly.GetExecutingAssembly().GetName().Version); } }

        static Version Norm(Version v) { return new Version(v.Major, v.Minor, Math.Max(0, v.Build)); }

        class Web : System.Net.WebClient
        {
            protected override System.Net.WebRequest GetWebRequest(Uri address)
            {
                var r = base.GetWebRequest(address);
                r.Timeout = 30000;
                return r;
            }
        }

        static Web Client()
        {
            System.Net.ServicePointManager.SecurityProtocol |= System.Net.SecurityProtocolType.Tls12;
            var c = new Web();
            c.Headers[System.Net.HttpRequestHeader.UserAgent] = "X23Tray/" + Current;
            c.Headers[System.Net.HttpRequestHeader.Accept] = "application/vnd.github+json";
            return c;
        }

        // Последний выпуск (без черновиков и пре-релизов). Исключение — если GitHub недоступен или ответ странный.
        public static Release Latest()
        {
            string json;
            using (var c = Client()) json = c.DownloadString("https://api.github.com/repos/" + Repo + "/releases/latest");
            var root = (Dictionary<string, object>)new System.Web.Script.Serialization.JavaScriptSerializer().DeserializeObject(json);
            Version v;
            if (!Version.TryParse(((string)root["tag_name"]).TrimStart('v', 'V'), out v)) throw new FormatException("tag");
            var r = new Release { Version = Norm(v), Page = (string)root["html_url"] };
            foreach (object o in (object[])root["assets"])
            {
                var a = (Dictionary<string, object>)o;
                if ((string)a["name"] != AssetName) continue;
                r.ExeUrl = (string)a["browser_download_url"];
                object d;
                if (a.TryGetValue("digest", out d) && d is string && ((string)d).StartsWith("sha256:")) r.Sha256 = ((string)d).Substring(7).ToLowerInvariant();
            }
            return r;
        }

        public static bool IsNewer(Release r) { return r != null && r.ExeUrl != null && r.Version > Current; }

        // Скачивает и проверяет выпуск, затем ставит его на место exe. Бросает исключение, если что-то не так;
        // при ошибке после переименования возвращает старый файл на место.
        public static void Install(Release r, string exe)
        {
            string tmp = exe + ".new", old = exe + ".old";
            try
            {
                using (var c = Client()) { c.Headers[System.Net.HttpRequestHeader.Accept] = "application/octet-stream"; c.DownloadFile(r.ExeUrl, tmp); }
                if (r.Sha256 != null)
                    using (var sha = System.Security.Cryptography.SHA256.Create())
                    using (var f = File.OpenRead(tmp))
                        if (BitConverter.ToString(sha.ComputeHash(f)).Replace("-", "").ToLowerInvariant() != r.Sha256) throw new InvalidDataException("SHA-256");
                var name = System.Reflection.AssemblyName.GetAssemblyName(tmp);
                if (name.Name != "X23Tray" || Norm(name.Version) != r.Version) throw new InvalidDataException("assembly " + name.Name + " " + name.Version);
                if (File.Exists(old)) File.Delete(old);
                File.Move(exe, old);
                try { File.Move(tmp, exe); }
                catch { File.Move(old, exe); throw; }
            }
            finally { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } }
        }

        // Новая версия убирает за собой X23Tray.exe.old, когда старый процесс завершится.
        public static void CleanupOld(string exe)
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                for (int i = 0; i < 20 && File.Exists(exe + ".old"); i++)
                {
                    try { File.Delete(exe + ".old"); } catch { Thread.Sleep(500); }
                }
            });
        }
    }

    // Таблица DPI: мышь сообщает только номер ступени, поэтому значения хранятся здесь.
    class Settings
    {
        public int[] Dpi = { 800, 1600, 2400, 3200, 6400, 12000 };
        public int LowBattery = 15;
        public string Lang = ""; // пусто — язык Windows
        public bool AutoUpdate = true;

        static string Dir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "X23Tray"); } }
        public static string FilePath { get { return Path.Combine(Dir, "settings.ini"); } }

        public static Settings Load()
        {
            var s = new Settings();
            try
            {
                if (!File.Exists(FilePath)) { s.Save(); return s; }
                foreach (string raw in File.ReadAllLines(FilePath))
                {
                    string line = raw.Trim();
                    if (line.StartsWith("#") || !line.Contains("=")) continue;
                    string k = line.Substring(0, line.IndexOf('=')).Trim().ToLowerInvariant();
                    string v = line.Substring(line.IndexOf('=') + 1).Trim();
                    int d;
                    if (k == "dpi")
                    {
                        var vals = new List<int>();
                        foreach (string part in v.Split(',', ' ', ';')) if (int.TryParse(part, out d) && d >= 100) vals.Add(d);
                        if (vals.Count >= 1 && vals.Count <= 8) s.Dpi = vals.ToArray();
                    }
                    else if (k == "lowbattery" && int.TryParse(v, out d) && d >= 0 && d <= 100) s.LowBattery = d;
                    else if (k == "lang") s.Lang = v;
                    else if (k == "updates") s.AutoUpdate = v != "0";
                }
            }
            catch { }
            return s;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                File.WriteAllText(FilePath,
                    L.T("ini.dpi") + "\n" +
                    "dpi=" + string.Join(",", Array.ConvertAll(Dpi, x => x.ToString())) + "\n" +
                    L.T("ini.low") + "\n" +
                    "lowbattery=" + LowBattery + "\n" +
                    L.T("ini.lang") + "\n" +
                    "lang=" + Lang + "\n" +
                    L.T("ini.updates") + "\n" +
                    "updates=" + (AutoUpdate ? 1 : 0) + "\n", new UTF8Encoding(false));
            }
            catch { }
        }
    }

    // Скрытое окно верхнего уровня: Windows шлёт таким окнам WM_DEVICECHANGE при подключении и отключении устройств.
    class DeviceWatcher : NativeWindow, IDisposable
    {
        public event Action Changed;
        public DeviceWatcher() { CreateHandle(new CreateParams()); }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0219) { var h = Changed; if (h != null) h(); } // WM_DEVICECHANGE
            base.WndProc(ref m);
        }
        public void Dispose() { DestroyHandle(); }
    }

    class TrayApp : ApplicationContext
    {
        readonly NotifyIcon tray = new NotifyIcon();
        readonly Control ui = new Control();
        readonly System.Windows.Forms.Timer poll = new System.Windows.Forms.Timer();
        Settings settings = Settings.Load();
        Mouse mouse;
        MouseStatus status;
        bool lowWarned;
        IntPtr iconHandle = IntPtr.Zero;

        readonly System.Windows.Forms.Timer updTimer = new System.Windows.Forms.Timer();
        readonly DeviceWatcher devices = new DeviceWatcher();
        readonly System.Windows.Forms.Timer devTimer = new System.Windows.Forms.Timer();
        int devChecks;                  // сколько ещё раз перепроверить после подключения/отключения устройства
        int knownDevices = -1;          // сколько подходящих устройств было при последней проверке
        bool shownOnline;               // значок сейчас показывает мышь на связи
        bool connecting, exiting;       // идёт поиск мыши в фоне; программа закрывается
        Link? lastLink;                 // через что мышь была на связи в последний раз — для сообщения о смене
        Release update;                 // найденная более новая версия
        Version notified;               // о какой версии уже напомнили в этом сеансе
        bool checking, installing, balloonIsUpdate;
        static readonly bool CanUpdate = System.Reflection.Assembly.GetExecutingAssembly().GetName().Name == "X23Tray"; // не X23Status.exe

        static readonly int[] RateHz = { 125, 250, 500, 1000, 2000, 4000, 8000 };
        static readonly byte[] RateCode = { 8, 4, 2, 1, 17, 18, 20 };

        public TrayApp(bool justUpdated)
        {
            if (L.IsKnown(settings.Lang)) L.Code = settings.Lang;
            ui.CreateControl();
            tray.Visible = true;
            tray.ContextMenuStrip = new ContextMenuStrip();
            tray.ContextMenuStrip.Opening += (s, e) => BuildMenu();
            tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) Refresh(); };
            poll.Interval = 30000;
            poll.Tick += (s, e) => Refresh();
            poll.Start();
            // Кабель вставили или вынули: 10 секунд раз в секунду проверяем, через что мышь теперь отвечает, —
            // кабелю нужно время, чтобы заработать, а донгл ещё какое-то время считает мышь на связи.
            devTimer.Interval = 1000;
            devTimer.Tick += (s, e) => { if (--devChecks <= 0 && (!WaitingForBluetooth || devChecks <= -20)) devTimer.Stop(); OnDevicesChanged(); };
            devices.Changed += StartSwitchWatch;
            tray.BalloonTipClicked += (s, e) => { if (balloonIsUpdate) InstallUpdate(); };
            // Первая проверка через минуту после запуска, дальше — раз в 6 часов.
            updTimer.Interval = justUpdated ? 6 * 3600 * 1000 : 60000;
            updTimer.Tick += (s, e) => { updTimer.Interval = 6 * 3600 * 1000; if (settings.AutoUpdate) CheckUpdate(false); };
            if (CanUpdate) updTimer.Start();
            Refresh();
            if (justUpdated) Balloon(L.T("balloon.updated", Updater.Current), ToolTipIcon.Info, false);
        }

        void Balloon(string text, ToolTipIcon icon, bool isUpdate)
        {
            balloonIsUpdate = isUpdate;
            tray.ShowBalloonTip(isUpdate ? 15000 : 5000, "X23Tray", text, icon);
        }

        void CheckUpdate(bool manual)
        {
            if (!CanUpdate || checking || installing) return;
            checking = true;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                Release r = null;
                try { r = Updater.Latest(); } catch { }
                ui.BeginInvoke(new Action(() =>
                {
                    checking = false;
                    if (r == null) { if (manual) Balloon(L.T("balloon.checkfail"), ToolTipIcon.Warning, false); return; }
                    update = Updater.IsNewer(r) ? r : null;
                    if (update == null) { if (manual) Balloon(L.T("balloon.latest", Updater.Current), ToolTipIcon.Info, false); return; }
                    if (manual || notified != update.Version)
                    {
                        notified = update.Version;
                        Balloon(L.T("balloon.update", update.Version), ToolTipIcon.Info, true);
                    }
                }));
            });
        }

        void InstallUpdate()
        {
            if (update == null || installing) return;
            installing = true;
            var r = update;
            string exe = Application.ExecutablePath;
            Balloon(L.T("balloon.downloading", r.Version), ToolTipIcon.Info, false);
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string error = null;
                try { Updater.Install(r, exe); } catch (Exception e) { error = e.Message; }
                ui.BeginInvoke(new Action(() =>
                {
                    if (error == null)
                    {
                        // Новый процесс дождётся, пока этот отпустит мьютекс единственного экземпляра.
                        try { System.Diagnostics.Process.Start(exe, "--updated"); } catch { }
                        ExitThread();
                        return;
                    }
                    installing = false;
                    Balloon(L.T("balloon.installfail", error.Length > 80 ? error.Substring(0, 80) : error), ToolTipIcon.Error, false);
                    try { System.Diagnostics.Process.Start(r.Page ?? Updater.ReleasesPage); } catch { }
                }));
            });
        }

        void Refresh()
        {
            // Мышь не на связи, а подходящих устройств несколько: возможно, она перешла на кабель или Bluetooth.
            if (mouse != null && status != null && status.LinkStatus == 0 && Mouse.Candidates().Count > 1) Disconnect();
            if (mouse == null) Connect();
            else if (!mouse.RequestStatus()) { Disconnect(); Connect(); }
            Redraw();
        }

        // Набор устройств изменился или мышь не на связи — подключаемся заново: Mouse.Open выберет то, через которое она отвечает.
        void StartSwitchWatch() { devChecks = 10; devTimer.Stop(); devTimer.Start(); }

        // Кабель главнее: если он есть, а мышь пока слушаем через донгл или Bluetooth, переходим на него,
        // как только мышь ответит через кабель.
        void OnDevicesChanged()
        {
            var list = Mouse.Candidates();
            bool changed = list.Count != knownDevices;
            knownDevices = list.Count;
            if (connecting) return;
            var cable = list.Find(c => c.Link == Link.Cable);
            if (cable != null && (mouse == null || mouse.Link != Link.Cable))
            {
                connecting = true;
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    Mouse m = null;
                    try { m = Mouse.TryOpen(cable); } catch { }
                    ui.BeginInvoke(new Action(() =>
                    {
                        connecting = false;
                        if (m != null && !exiting) { Disconnect(); Use(m); devTimer.Stop(); }
                        else
                        {
                            if (m != null) m.Dispose();
                            if (changed || !Online) { Disconnect(); Connect(); }
                        }
                        Redraw();
                    }));
                });
                return;
            }
            if (changed || !Online) { Disconnect(); Connect(); Redraw(); }
        }

        // Мышь перешла на Bluetooth, а ответа по нему ещё нет — соединение BLE поднимается.
        bool WaitingForBluetooth { get { return btWait && !Online; } }
        bool btWait;

        // Поиск мыши идёт в фоне: проверка каждого устройства ждёт ответа (по Bluetooth — до 4,5 с),
        // а меню и значок не должны подвисать.
        void Connect()
        {
            if (connecting || mouse != null) return;
            connecting = true;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                Mouse m = null;
                try { m = Mouse.Open(); } catch { }
                ui.BeginInvoke(new Action(() =>
                {
                    connecting = false;
                    if (mouse != null || exiting) { if (m != null) m.Dispose(); return; }
                    Use(m);
                    Redraw();
                }));
            });
        }

        void Use(Mouse m)
        {
            Attach(m);
            btWait = mouse != null && mouse.Link == Link.Bluetooth && mouse.Probed == null;
            if (mouse == null) return;
            if (mouse.Probed != null) OnStatus(mouse.Probed); // по Bluetooth не ждём второй ответ ~3 с
            if (mouse != null && !mouse.RequestStatus()) Disconnect();
        }

        void Attach(Mouse m)
        {
            mouse = m;
            if (mouse == null) return;
            mouse.StatusReceived += s => ui.BeginInvoke(new Action(() => OnStatus(s)));
            mouse.Lost += () => ui.BeginInvoke(new Action(() => { StartSwitchWatch(); Disconnect(); Redraw(); }));
        }

        void Disconnect()
        {
            if (mouse != null) { mouse.Dispose(); mouse = null; }
            status = null;
        }

        void OnStatus(MouseStatus s)
        {
            bool wasOnline = Online;
            status = s;
            if (s.LinkStatus != 0) btWait = false;
            // Мышь только что пропала со связи, а устройств несколько — скорее всего, она перешла на кабель
            // или обратно на донгл: переподключаемся сразу, не дожидаясь следующего опроса.
            if (wasOnline && s.LinkStatus == 0 && Mouse.Candidates().Count > 1)
            {
                ui.BeginInvoke(new Action(() => { StartSwitchWatch(); Disconnect(); Refresh(); }));
                return;
            }
            // Мышь перешла на кабель, донгл или Bluetooth — коротко сообщаем (но не при запуске).
            if (s.LinkStatus != 0)
            {
                if (lastLink.HasValue && lastLink.Value != s.Link) Balloon(L.T("menu.link", LinkName(s.Link)), ToolTipIcon.Info, false);
                lastLink = s.Link;
            }
            if (s.LinkStatus != 0 && s.BatteryStatus == 0 && s.Battery <= settings.LowBattery)
            {
                if (!lowWarned)
                {
                    lowWarned = true;
                    tray.ShowBalloonTip(5000, "X23", L.T("balloon.low", s.Battery), ToolTipIcon.Warning);
                }
            }
            else if (s.Battery > settings.LowBattery + 5 || s.BatteryStatus != 0) lowWarned = false;
            Redraw();
        }

        bool Online { get { return mouse != null && status != null && status.LinkStatus != 0; } }
        int DpiStep { get { return status != null && status.SensorType != 17 ? 50 : 100; } }

        string RateText(int code)
        {
            int i = Array.IndexOf(RateCode, (byte)code);
            return i >= 0 ? L.T("rate.hz", RateHz[i]) : L.T("rate.code", code);
        }

        string BatteryText()
        {
            if (status.BatteryStatus == 1) return L.T("battery.charging");
            if (status.BatteryStatus == 2) return L.T("battery.full");
            return status.Battery + "%";
        }

        string LinkText() { return LinkName(status.Link); }

        static string LinkName(Link k) { return L.T(k == Link.Cable ? "link.cable" : k == Link.Bluetooth ? "link.bt" : "link.24"); }

        string DpiValueText()
        {
            int lvl = status.Level;
            return lvl >= 0 && lvl < settings.Dpi.Length ? settings.Dpi[lvl] + " DPI" : "DPI";
        }

        string CurrentDpiText() { return L.T("dpi.level", DpiValueText(), status.Level + 1); }

        // NotifyIcon.Text в .NET Framework принимает не больше 63 символов, длиннее — исключение,
        // и подсказка застревает на старом тексте. Поэтому тексты короткие, а на всякий случай — обрезка.
        public const int TipMax = 63;
        public static string Tip(string s) { return s.Length > TipMax ? s.Substring(0, TipMax - 1) + "…" : s; }

        void Redraw()
        {
            // Пока мышь переходит между кабелем и донглом (до 10 с), значок не сереет, а держит последнее состояние.
            if (!Online && (devTimer.Enabled || connecting) && shownOnline)
            {
                if (WaitingForBluetooth) tray.Text = Tip(L.T("tip.btconnecting"));
                return;
            }
            shownOnline = Online;
            string tip;
            if (WaitingForBluetooth && devTimer.Enabled) tip = L.T("tip.btconnecting");
            else if (mouse == null) tip = L.T(connecting ? "tip.wait" : "tip.nodongle");
            else if (status == null) tip = L.T("tip.wait");
            else if (status.LinkStatus == 0) tip = L.T("tip.offline");
            else tip = L.T("tip.status", BatteryText(), DpiValueText(), RateText(status.ReportRate), LinkText());
            tray.Text = Tip(tip);
            SetIcon();
        }

        // Значок: силуэт мыши и под ним батарейка — заливка слева направо по заряду, цвет по уровню;
        // ⚡ — заряжается; всё серое — мышь спит, не на связи или донгл не найден. Число — в подсказке и меню.
        public static readonly Color Green = Color.FromArgb(35, 170, 70), Orange = Color.FromArgb(235, 150, 20),
            Red = Color.FromArgb(225, 45, 35), Gray = Color.FromArgb(140, 140, 140);

        void SetIcon()
        {
            Size sz = SystemInformation.SmallIconSize;
            int w = Math.Max(16, sz.Width), h = Math.Max(16, sz.Height);
            using (var bmp = new Bitmap(w, h))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                Color fill = Gray; float level = 0f; bool charging = false, offline = !Online;
                if (!offline)
                {
                    charging = status.BatteryStatus == 1;
                    int b = status.BatteryStatus == 2 ? 100 : Math.Max(0, Math.Min(100, status.Battery));
                    if (charging && b == 0) b = 100;                       // заряд во время зарядки неизвестен
                    fill = b <= settings.LowBattery ? Red : b <= 40 ? Orange : Green;
                    level = Math.Max(0.12f, b / 100f);
                }
                Draw(g, w, h, fill, level, charging, offline);
                IntPtr hIcon = bmp.GetHicon();
                var old = tray.Icon;
                tray.Icon = Icon.FromHandle(hIcon);
                if (old != null) old.Dispose();
                if (iconHandle != IntPtr.Zero) Native.DestroyIcon(iconHandle);
                iconHandle = hIcon;
            }
        }

        // Рисуется на сетке 32×32 и масштабируется под настоящий размер значка (16, 20, 24, 32…).
        public static void Draw(Graphics g, int w, int h, Color fill, float level, bool charging, bool offline)
        {
            float u = Math.Min(w, h) / 32f;
            g.TranslateTransform((w - 32 * u) / 2f, (h - 32 * u) / 2f);
            var outline = Color.FromArgb(235, 20, 20, 20);
            var shell = offline ? Color.FromArgb(150, 150, 150) : Color.FromArgb(245, 245, 245);
            var detail = offline ? Color.FromArgb(90, 90, 90) : Color.FromArgb(50, 55, 65);

            // Мышь: светлый корпус-капсула, разрез между кнопками и колёсико.
            var body = new RectangleF(8 * u, 0.8f * u, 16 * u, 19.6f * u);
            using (var path = RoundRect(body, 7.8f * u))
            {
                using (var br = new SolidBrush(shell)) g.FillPath(br, path);
                using (var pen = new Pen(outline, Math.Max(1f, 1.4f * u))) g.DrawPath(pen, path);
            }
            using (var pen = new Pen(detail, Math.Max(1f, 1.3f * u)))
                g.DrawLine(pen, 16 * u, body.Y + 0.6f * u, 16 * u, 9 * u);
            using (var path = RoundRect(new RectangleF(14.4f * u, 3.4f * u, 3.2f * u, 5 * u), 1.6f * u))
            using (var br = new SolidBrush(detail)) g.FillPath(br, path);

            // Батарейка: корпус с «пипкой» справа, заливка слева направо.
            var bat = new RectangleF(3 * u, 21.8f * u, 23 * u, 9 * u);
            var nub = new RectangleF(bat.Right, bat.Y + 2.5f * u, 2.5f * u, 4 * u);
            using (var br = new SolidBrush(outline)) g.FillRectangle(br, nub);
            using (var path = RoundRect(bat, 2 * u))
            {
                using (var br = new SolidBrush(Color.FromArgb(245, 35, 35, 35))) g.FillPath(br, path);
                if (level > 0)
                {
                    var inner = RectangleF.Inflate(bat, -1.6f * u, -1.6f * u);
                    using (var br = new SolidBrush(fill)) g.FillRectangle(br, inner.X, inner.Y, inner.Width * level, inner.Height);
                }
                using (var pen = new Pen(offline ? Color.FromArgb(150, 150, 150) : Color.FromArgb(235, 235, 235), Math.Max(1f, 1.3f * u)))
                    g.DrawPath(pen, path);
            }

            // Зарядка: крупная молния поверх батарейки, с тёмной обводкой — видна и на 16 px.
            if (charging)
            {
                float cx = bat.X + bat.Width / 2f, top = 18.5f * u, bot = 32 * u;
                var bolt = new GraphicsPath();
                bolt.AddPolygon(new[] {
                    new PointF(cx + 2.2f * u, top), new PointF(cx - 4.2f * u, 26 * u), new PointF(cx - 0.2f * u, 26 * u),
                    new PointF(cx - 2.2f * u, bot), new PointF(cx + 4.2f * u, 24.4f * u), new PointF(cx + 0.2f * u, 24.4f * u) });
                using (bolt)
                {
                    using (var pen = new Pen(outline, Math.Max(1.2f, 1.8f * u)) { LineJoin = LineJoin.Round }) g.DrawPath(pen, bolt);
                    using (var br = new SolidBrush(Color.FromArgb(255, 225, 40))) g.FillPath(br, bolt);
                }
            }
            g.ResetTransform();
        }

        static GraphicsPath RoundRect(RectangleF r, float rad)
        {
            var p = new GraphicsPath(); float d = rad * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure(); return p;
        }

        static ToolStripMenuItem Info(string t) { return new ToolStripMenuItem(t) { Enabled = false }; }

        static ToolStripMenuItem Item(string text, bool check, EventHandler click)
        {
            var it = new ToolStripMenuItem(text) { Checked = check };
            it.Click += click;
            return it;
        }

        void BuildMenu()
        {
            var m = tray.ContextMenuStrip; m.Items.Clear();
            var head = new ToolStripMenuItem("EWEADN X23 series") { Enabled = false };
            head.Font = new Font(head.Font, FontStyle.Bold);
            m.Items.Add(head);
            if (update != null && !installing)
            {
                var inst = Item(L.T("menu.install", update.Version), false, (s, e) => InstallUpdate());
                inst.Font = new Font(inst.Font, FontStyle.Bold);
                m.Items.Add(inst);
            }
            if (mouse == null) m.Items.Add(Info(L.T(connecting ? "menu.wait" : "menu.nodongle")));
            else if (status == null) m.Items.Add(Info(L.T("menu.wait")));
            else if (!Online) m.Items.Add(Info(L.T("menu.offline")));
            else
            {
                m.Items.Add(Info(L.T("menu.battery", BatteryText())));
                m.Items.Add(Info(L.T("menu.link", LinkText())));
                m.Items.Add(Info(L.T("menu.now", CurrentDpiText())));
                m.Items.Add(Info(L.T("menu.rate", RateText(status.ReportRate))));
                m.Items.Add(new ToolStripSeparator());
                m.Items.Add(DpiMenu());
                m.Items.Add(RateMenu());
            }
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add(Item(L.T("menu.web"), false, (s, e) => OpenWeb()));
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add(Item(L.T("menu.refresh"), false, (s, e) => Refresh()));
            m.Items.Add(Item(L.T("menu.autostart"), Autostart, (s, e) => Autostart = !Autostart));
            m.Items.Add(Item(L.T("menu.opensettings"), false, (s, e) => OpenSettings()));
            m.Items.Add(LangMenu());
            if (CanUpdate) m.Items.Add(UpdatesMenu());
            m.Items.Add(Item(L.T("menu.exit"), false, (s, e) => ExitThread()));
        }

        ToolStripMenuItem LangMenu()
        {
            var lang = new ToolStripMenuItem(L.T("menu.lang"));
            for (int i = 0; i < L.Codes.Length; i++)
            {
                string code = L.Codes[i];
                lang.DropDownItems.Add(Item(L.Names[i], settings.Lang == code, (s, e) => SetLanguage(code)));
            }
            lang.DropDownItems.Add(new ToolStripSeparator());
            lang.DropDownItems.Add(Item(L.T("menu.system"), settings.Lang == "", (s, e) => SetLanguage("")));
            return lang;
        }

        ToolStripMenuItem UpdatesMenu()
        {
            var upd = new ToolStripMenuItem(L.T("menu.updates"));
            upd.DropDownItems.Add(Info(L.T("menu.version", Updater.Current)));
            upd.DropDownItems.Add(Item(L.T("menu.checknow"), false, (s, e) => CheckUpdate(true)));
            upd.DropDownItems.Add(Item(L.T("menu.autoupdate"), settings.AutoUpdate, (s, e) => { settings.AutoUpdate = !settings.AutoUpdate; settings.Save(); }));
            upd.DropDownItems.Add(new ToolStripSeparator());
            upd.DropDownItems.Add(Item(L.T("menu.releases"), false, (s, e) => { try { System.Diagnostics.Process.Start(Updater.ReleasesPage); } catch { } }));
            return upd;
        }

        // Пустой код — снова язык Windows.
        void SetLanguage(string code)
        {
            L.Code = L.IsKnown(code) ? code : L.Auto();
            settings.Lang = code;
            settings.Save();
            Redraw();
        }

        ToolStripMenuItem DpiMenu()
        {
            var dpi = new ToolStripMenuItem(L.T("menu.dpi"));
            for (int i = 0; i < settings.Dpi.Length; i++)
            {
                int idx = i;
                dpi.DropDownItems.Add(Item((i + 1) + ":  " + settings.Dpi[i] + " DPI", status.Level == i, (s, e) => SetDpiLevel(idx)));
            }
            dpi.DropDownItems.Add(new ToolStripSeparator());
            dpi.DropDownItems.Add(Item(L.T("menu.dpiedit"), false, (s, e) => OpenSettings()));
            return dpi;
        }

        ToolStripMenuItem RateMenu()
        {
            var rate = new ToolStripMenuItem(L.T("menu.ratemenu"));
            int maxIdx;
            switch (status.MaxReportRate) { case 8: maxIdx = 6; break; case 4: maxIdx = 5; break; case 2: maxIdx = 4; break; case 49: maxIdx = 1; break; default: maxIdx = 3; break; }
            for (int i = 0; i <= maxIdx; i++)
            {
                byte code = RateCode[i];
                rate.DropDownItems.Add(Item(L.T("rate.hz", RateHz[i]), status.ReportRate == code,
                    (s, e) => Run(L.T("what.rate", RateText(code)), () => mouse.Send(4, new byte[] { code }, 0), null)));
            }
            return rate;
        }

        // Выполняет команду в фоне; при успехе применяет изменение к настройкам и сохраняет их.
        void Run(string what, Func<bool> action, Action onSuccess)
        {
            if (mouse == null) return;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                bool ok;
                try { ok = action(); } catch { ok = false; }
                ui.BeginInvoke(new Action(() =>
                {
                    if (ok && onSuccess != null) { onSuccess(); settings.Save(); }
                    if (!ok) tray.ShowBalloonTip(4000, "X23", L.T("balloon.nack", what), ToolTipIcon.Error);
                    Refresh();
                }));
            });
        }

        // Ступень DPI задаётся вместе со всей таблицей, отдельно по X и по Y — как в веб-утилите.
        void SetDpiLevel(int level)
        {
            int[] table = settings.Dpi;
            int step = DpiStep, max = status.SensorType == 80 ? 30000 : status.SensorType == 149 ? 26000 : 12000;
            Run("DPI " + table[level], () =>
            {
                foreach (byte axis in new byte[] { 2, 18 })
                {
                    var p = new List<byte>();
                    p.Add((byte)level);
                    int mask = 0; for (int i = 0; i < table.Length && i < 8; i++) mask |= 1 << i;
                    p.Add((byte)mask);
                    for (int i = 0; i < 8; i++)
                    {
                        int v = i < table.Length ? Math.Max(step, Math.Min(max, table[i])) : 0;
                        int code = i < table.Length ? v / step - 1 : -1;
                        p.Add((byte)(code & 255)); p.Add((byte)((code >> 8) & 255));
                    }
                    if (!mouse.SendWithAxis(2, axis, p.ToArray(), 255)) return false;
                    Thread.Sleep(200);
                }
                return true;
            }, null);
        }

        // Официальная веб-утилита (Chrome или Edge): кнопки, подсветка, сон, датчик, LOD, макросы.
        // Для X23 Pro открываем сразу страницу устройства, для остальных моделей — общий вход E-HUB.
        void OpenWeb()
        {
            ushort pid = mouse != null ? mouse.Pid : (ushort)0x026F;
            string url = pid == 0x026F || pid == 0x026E
                ? "https://hub.eweadn.cn/ydx/web/index.html#/device?productId=" + pid + "&vendorId=1267&productName=X23+Pro+Receiver"
                : "https://hub.eweadn.cn/";
            try { System.Diagnostics.Process.Start(url); } catch { }
        }

        void OpenSettings()
        {
            settings.Save();
            var p = System.Diagnostics.Process.Start("notepad.exe", "\"" + Settings.FilePath + "\"");
            if (p == null) return;
            p.EnableRaisingEvents = true;
            p.Exited += (s, e) => ui.BeginInvoke(new Action(() =>
            {
                settings = Settings.Load();
                L.Code = L.IsKnown(settings.Lang) ? settings.Lang : L.Auto();
                Redraw();
            }));
        }

        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        static bool Autostart
        {
            get { using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && k.GetValue("X23Tray") != null; }
            set
            {
                using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (value) k.SetValue("X23Tray", "\"" + Application.ExecutablePath + "\"");
                    else k.DeleteValue("X23Tray", false);
                }
            }
        }

        protected override void ExitThreadCore()
        {
            exiting = true;
            poll.Stop();
            Disconnect();
            updTimer.Stop();
            devTimer.Stop();
            devices.Dispose();
            tray.Visible = false;
            tray.Dispose();
            if (iconHandle != IntPtr.Zero) Native.DestroyIcon(iconHandle);
            base.ExitThreadCore();
        }
    }

    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            L.Code = L.Auto();
            if (args.Length > 0 && args[0] == "--status") { PrintStatus(args); return; }
            if (args.Length > 0 && args[0] == "--test") { SelfTest(); return; }
            if (args.Length > 1 && args[0] == "--render") { RenderSamples(args[1]); return; }
            if (args.Length > 0 && args[0] == "--check-update") { CheckUpdate(args); return; }
            bool updated = args.Length > 0 && args[0] == "--updated";
            using (var mtx = new Mutex(false, "X23Tray-single-instance"))
            {
                // После обновления ждём, пока старая версия закроется и отпустит мьютекс.
                bool owned;
                try { owned = mtx.WaitOne(updated ? 20000 : 0); } catch (AbandonedMutexException) { owned = true; }
                if (!owned) return;
                try
                {
                    if (updated) Updater.CleanupOld(Application.ExecutablePath);
                    Application.EnableVisualStyles();
                    Application.SetCompatibleTextRenderingDefault(false);
                    Application.Run(new TrayApp(updated));
                }
                finally { mtx.ReleaseMutex(); }
            }
        }

        // Для проверки из консоли: X23Status.exe --check-update [путь\к\X23Tray.exe — поставить туда последний выпуск]
        static void CheckUpdate(string[] args)
        {
            Console.WriteLine("current=" + Updater.Current);
            var r = Updater.Latest();
            Console.WriteLine("latest=" + r.Version + " exe=" + r.ExeUrl + " sha256=" + r.Sha256 + " newer=" + Updater.IsNewer(r));
            if (args.Length > 1)
            {
                Updater.Install(r, Path.GetFullPath(args[1]));
                Console.WriteLine("installed " + System.Reflection.AssemblyName.GetAssemblyName(args[1]).Version + " into " + args[1]);
            }
        }

        // Проверка таблицы переводов: X23Status.exe --test
        static void SelfTest()
        {
            int bad = 0;
            foreach (string code in L.Codes)
            {
                L.Code = code;
                foreach (string key in L.Keys)
                {
                    if (L.Width(key) != L.Codes.Length) { Console.WriteLine(code + " " + key + ": " + L.Width(key) + " of " + L.Codes.Length + " columns"); bad++; continue; }
                    if (L.T(key, 1, 2, 3, 4) == key) { Console.WriteLine(code + " " + key + ": missing"); bad++; }
                }
            }
            // Самая длинная подсказка в каждом языке должна влезать в NotifyIcon.Text без обрезки.
            foreach (string code in L.Codes)
            {
                L.Code = code;
                var tips = new List<string> { L.T("tip.nodongle"), L.T("tip.wait"), L.T("tip.offline"), L.T("tip.btconnecting") };
                foreach (string bat in new[] { "100%", L.T("battery.charging"), L.T("battery.full") })
                    foreach (string link in new[] { "link.24", "link.cable", "link.bt" })
                        tips.Add(L.T("tip.status", bat, "12000 DPI", L.T("rate.hz", 8000), L.T(link)));
                foreach (string tip in tips)
                    if (tip.Length > TrayApp.TipMax) { Console.WriteLine(code + " tooltip " + tip.Length + " > " + TrayApp.TipMax + ": " + tip.Replace("\n", " | ")); bad++; }
            }
            Console.WriteLine(bad == 0 ? "OK: " + L.KeyCount + " keys x " + L.Codes.Length + " languages, tooltips <= " + TrayApp.TipMax : bad + " problems");
        }

        static void RenderSamples(string dir)
        {
            // имя, цвет, заряд, заряжается, не на связи
            var cases = new object[][] {
                new object[] { "100", TrayApp.Green, 1f, false, false }, new object[] { "64", TrayApp.Green, 0.64f, false, false },
                new object[] { "33", TrayApp.Orange, 0.33f, false, false }, new object[] { "9", TrayApp.Red, 0.12f, false, false },
                new object[] { "chg", TrayApp.Green, 0.7f, true, false }, new object[] { "off", TrayApp.Gray, 0f, false, true } };
            Directory.CreateDirectory(dir);
            foreach (int size in new[] { 16, 20, 24, 32 })
                foreach (var c in cases)
                    using (var bmp = new Bitmap(size, size))
                    using (var g = Graphics.FromImage(bmp))
                    {
                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        TrayApp.Draw(g, size, size, (Color)c[1], (float)c[2], (bool)c[3], (bool)c[4]);
                        bmp.Save(Path.Combine(dir, size + "_" + c[0] + ".png"));
                    }
        }

        // Для проверки из консоли: X23Tray.exe --status > out.txt
        static void PrintStatus(string[] args)
        {
            var m = Mouse.Open();
            if (m == null) { Console.WriteLine("device not found"); return; }
            foreach (var c in Mouse.Candidates()) Console.WriteLine("found " + c.Link + " pid=0x" + c.Pid.ToString("x4") + " " + c.Input);
            Console.WriteLine("pid=0x" + m.Pid.ToString("x4") + " link=" + m.Link);
            var done = new ManualResetEvent(false);
            m.StatusReceived += s =>
            {
                Console.WriteLine("link={0} level={1} rate={2} battery={3} batteryStatus={4} maxRate={5} sensor={6} via={7}",
                    s.LinkStatus, s.Level, s.ReportRate, s.Battery, s.BatteryStatus, s.MaxReportRate, s.SensorType, s.Link);
                done.Set();
            };
            Console.WriteLine("request=" + m.RequestStatus());
            if (!done.WaitOne(5000)) Console.WriteLine("no status report");
            if (args.Length > 2 && args[1] == "--rate")
            {
                done.Reset();
                Console.WriteLine("set rate code " + args[2] + " ack=" + m.Send(4, new byte[] { byte.Parse(args[2]) }, 0));
                m.RequestStatus();
                if (!done.WaitOne(5000)) Console.WriteLine("no status report");
            }
            m.Dispose();
        }
    }
}
