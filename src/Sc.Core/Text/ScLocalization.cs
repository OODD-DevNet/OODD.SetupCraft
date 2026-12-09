using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using SetupCraft.Core.Serialization;

namespace SetupCraft.Core.Text
{
    /// <summary>安装器可选语言（Code 为大小写不敏感的语言标识，如 zh-CN / en / pt-BR）。</summary>
    public sealed class ScLanguageInfo
    {
        public string Code { get; private set; }
        public string NativeName { get; private set; }
        public string EnglishName { get; private set; }

        public ScLanguageInfo(string code, string native, string english)
        {
            Code = code; NativeName = native; EnglishName = english;
        }

        public override string ToString() { return NativeName + " (" + Code + ")"; }
    }

    /// <summary>
    /// SetupCraft 安装器多语言词表（零 UI 依赖，net40）。
    /// ① 内置宿主文案（导航/阶段/进度/错误），24 种语言；
    /// ② 工程可选 I18N 区段：{"en":{"原文":"译文"},...} 逐句覆盖设计页文案；
    ///    未翻译的语种按 当前语种 -> en -> 原文 三级回退，绝不显示空白/占位符。
    /// 工程文案走"整句映射"而非改 PageModel：Studio 设计态仍看到原始文案，只有运行时替换。
    /// </summary>
    public static class ScLocalization
    {
        public const string DefaultCode = "zh-CN";

        // 键顺序必须与每行 | 分隔值顺序一致（首个三字段为 code|native|english）
        private static readonly string[] Keys =
        {
            "wizard.back", "wizard.cancel", "wizard.next", "wizard.install", "wizard.finish",
            "wizard.close", "install.running", "install.success", "install.failure", "install.browse",
            "install.folder", "install.pathTip", "error.license", "error.hook", "event.cancel",
            "event.end", "error.startFailed", "error.noBackend", "ui.language", "install.clickFinish"
        };

        private static readonly string[] Rows =
        {
            "zh-CN|简体中文|Chinese (Simplified)|上一步|取消|下一步|安装|完成|关闭|正在安装|安装完成|安装未完成|浏览…|选择安装目录|可手动输入，或点击“浏览…”选择安装目录|请先勾选同意许可协议|页面离开钩子失败，已阻止安装|用户取消安装|安装流程结束|安装程序启动失败：|没有可用的 UI 承载体。|语言|点击“完成”关闭安装程序。",
            "zh-TW|繁體中文|Chinese (Traditional)|上一步|取消|下一步|安裝|完成|關閉|正在安裝|安裝完成|安裝未完成|瀏覽…|選擇安裝目錄|可手動輸入，或點擊「瀏覽…」選擇安裝目錄|請先勾選同意授權協議|頁面離開鉤子失敗，已阻止安裝|使用者取消安裝|安裝流程結束|安裝程式啟動失敗：|沒有可用的 UI 承載體。|語言|點擊「完成」關閉安裝程式。",
            "en|English|English|Back|Cancel|Next|Install|Finish|Close|Installing|Installation complete|Installation failed|Browse…|Choose install folder|Type a path or click “Browse…” to choose a folder|Please accept the license agreement first|Page leave hook failed; installation blocked|Installation cancelled by user|Installation flow finished|Failed to start installer: |No UI backend available.|Language|Click “Finish” to close the installer.",
            "de|Deutsch|German|Zurück|Abbrechen|Weiter|Installieren|Fertig|Schließen|Installation läuft|Installation abgeschlossen|Installation fehlgeschlagen|Durchsuchen…|Installationsordner wählen|Pfad eingeben oder „Durchsuchen…“ klicken|Bitte zuerst die Lizenz akzeptieren|Seiten-Hook fehlgeschlagen; Installation blockiert|Installation vom Benutzer abgebrochen|Installationsvorgang beendet|Installer konnte nicht gestartet werden: |Keine UI-Backend verfügbar.|Sprache|Klicken Sie auf „Fertig“, um den Installer zu schließen.",
            "fr|Français|French|Retour|Annuler|Suivant|Installer|Terminer|Fermer|Installation en cours|Installation terminée|Installation échouée|Parcourir…|Choisir le dossier d'installation|Saisissez un chemin ou cliquez sur « Parcourir… »|Veuillez d'abord accepter le contrat de licence|Hook de sortie de page échoué ; installation bloquée|Installation annulée par l'utilisateur|Processus d'installation terminé|Échec du démarrage de l'installateur : |Aucun backend d'interface disponible.|Langue|Cliquez sur « Terminer » pour fermer l'installateur.",
            "es|Español|Spanish|Atrás|Cancelar|Siguiente|Instalar|Finalizar|Cerrar|Instalando|Instalación completada|Instalación fallida|Examinar…|Elegir carpeta de instalación|Escriba una ruta o haga clic en «Examinar…»|Acepte primero el contrato de licencia|Hook de salida de página fallido; instalación bloqueada|Instalación cancelada por el usuario|Proceso de instalación finalizado|Error al iniciar el instalador: |No hay backend de interfaz disponible.|Idioma|Haga clic en «Finalizar» para cerrar el instalador.",
            "it|Italiano|Italian|Indietro|Annulla|Avanti|Installa|Fine|Chiudi|Installazione in corso|Installazione completata|Installazione non riuscita|Sfoglia…|Scegli cartella di installazione|Digita un percorso o fai clic su «Sfoglia…»|Accetta prima il contratto di licenza|Hook di uscita pagina non riuscito; installazione bloccata|Installazione annullata dall'utente|Processo di installazione terminato|Avvio del programma di installazione non riuscito: |Nessun backend UI disponibile.|Lingua|Fai clic su «Fine» per chiudere il programma di installazione.",
            "pt-BR|Português (Brasil)|Portuguese (Brazil)|Voltar|Cancelar|Avançar|Instalar|Concluir|Fechar|Instalando|Instalação concluída|Instalação falhou|Procurar…|Escolher pasta de instalação|Digite um caminho ou clique em “Procurar…”|Aceite o contrato de licença primeiro|Hook de saída da página falhou; instalação bloqueada|Instalação cancelada pelo usuário|Processo de instalação finalizado|Falha ao iniciar o instalador: |Nenhum backend de interface disponível.|Idioma|Clique em “Concluir” para fechar o instalador.",
            "ru|Русский|Russian|Назад|Отмена|Далее|Установить|Готово|Закрыть|Идёт установка|Установка завершена|Установка не удалась|Обзор…|Выбрать папку установки|Введите путь или нажмите «Обзор…»|Сначала примите лицензионное соглашение|Ошибка обработчика выхода со страницы; установка заблокирована|Установка отменена пользователем|Процесс установки завершён|Не удалось запустить установщик: |Нет доступного UI-бэкенда.|Язык|Нажмите «Готово», чтобы закрыть установщик.",
            "ja|日本語|Japanese|戻る|キャンセル|次へ|インストール|完了|閉じる|インストール中|インストール完了|インストール失敗|参照…|インストール先を選択|パスを入力するか「参照…」をクリックしてください|先にライセンス契約に同意してください|ページ離脱フックが失敗しました。インストールを中止しました|ユーザーがインストールをキャンセルしました|インストール処理が終了しました|インストーラーの起動に失敗しました：|利用可能な UI バックエンドがありません。|言語|「完了」をクリックしてインストーラーを閉じてください。",
            "ko|한국어|Korean|뒤로|취소|다음|설치|완료|닫기|설치 중|설치 완료|설치 실패|찾아보기…|설치 폴더 선택|경로를 입력하거나 “찾아보기…”를 클릭하세요|먼저 라이선스에 동의해 주세요|페이지 이탈 후크 실패로 설치가 차단되었습니다|사용자가 설치를 취소했습니다|설치 흐름이 종료되었습니다|설치 프로그램을 시작하지 못했습니다: |사용 가능한 UI 백엔드가 없습니다.|언어|“완료”를 클릭해 설치 프로그램을 닫으세요.",
            "nl|Nederlands|Dutch|Terug|Annuleren|Volgende|Installeren|Gereed|Sluiten|Bezig met installeren|Installatie voltooid|Installatie mislukt|Bladeren…|Installatiemap kiezen|Typ een pad of klik op “Bladeren…”|Accepteer eerst de licentieovereenkomst|Page-afsluithook mislukt; installatie geblokkeerd|Installatie door gebruiker geannuleerd|Installatieproces beëindigd|Kan installatieprogramma niet starten: |Geen UI-backend beschikbaar.|Taal|Klik op “Gereed” om het installatieprogramma te sluiten.",
            "pl|Polski|Polish|Wstecz|Anuluj|Dalej|Zainstaluj|Zakończ|Zamknij|Trwa instalacja|Instalacja zakończona|Instalacja nie powiodła się|Przeglądaj…|Wybierz folder instalacji|Wpisz ścieżkę lub kliknij „Przeglądaj…”|Najpierw zaakceptuj licencję|Hook wyjścia ze strony nie powiódł się; instalacja zablokowana|Instalacja anulowana przez użytkownika|Proces instalacji zakończony|Nie udało się uruchomić instalatora: |Brak dostępnego backendu UI.|Język|Kliknij „Zakończ”, aby zamknąć instalator.",
            "tr|Türkçe|Turkish|Geri|İptal|İleri|Yükle|Bitir|Kapat|Yükleniyor|Kurulum tamamlandı|Kurulum başarısız|Gözat…|Kurulum klasörünü seç|Bir yol yazın veya “Gözat…” düğmesine tıklayın|Lütfen önce lisansı kabul edin|Sayfa çıkış kancası başarısız; kurulum engellendi|Kurulum kullanıcı tarafından iptal edildi|Kurulum akışı sona erdi|Yükleyici başlatılamadı: |Kullanılabilir UI arka ucu yok.|Dil|Yükleyiciyi kapatmak için “Bitir” düğmesine tıklayın.",
            "ar|العربية|Arabic|السابق|إلغاء|التالي|تثبيت|إنهاء|إغلاق|جارٍ التثبيت|اكتمل التثبيت|فشل التثبيت|استعراض…|اختر مجلد التثبيت|أدخل مسارًا أو انقر على «استعراض…»|يرجى قبول الترخيص أولاً|فشل خطاف مغادرة الصفحة؛ تم منع التثبيت|ألغى المستخدم التثبيت|انتهت عملية التثبيت|تعذر بدء المثبّت: |لا توجد واجهة مستخدم متاحة.|اللغة|انقر على «إنهاء» لإغلاق المثبّت.",
            "hi|हिन्दी|Hindi|पिछला|रद्द करें|आगे|स्थापित करें|समाप्त|बंद करें|स्थापना हो रही है|स्थापना पूरी हुई|स्थापना विफल|ब्राउज़ करें…|स्थापना फ़ोल्डर चुनें|पथ दर्ज करें या “ब्राउज़ करें…” पर क्लिक करें|कृपया पहले लाइसेंस स्वीकार करें|पृष्ठ छोड़ने वाला हुक विफल; स्थापना रोक दी गई|उपयोगकर्ता ने स्थापना रद्द की|स्थापना प्रक्रिया समाप्त|इंस्टॉलर शुरू नहीं हो सका: |कोई UI बैकएंड उपलब्ध नहीं है।|भाषा|इंस्टॉलर बंद करने के लिए “समाप्त” पर क्लिक करें।",
            "id|Bahasa Indonesia|Indonesian|Kembali|Batal|Berikutnya|Pasang|Selesai|Tutup|Sedang memasang|Pemasangan selesai|Pemasangan gagal|Jelajahi…|Pilih folder pemasangan|Ketik jalur atau klik “Jelajahi…”|Setujui lisensi terlebih dahulu|Hook keluar halaman gagal; pemasangan diblokir|Pemasangan dibatalkan pengguna|Proses pemasangan selesai|Gagal memulai installer: |Tidak ada backend UI tersedia.|Bahasa|Klik “Selesai” untuk menutup installer.",
            "vi|Tiếng Việt|Vietnamese|Quay lại|Hủy|Tiếp|Cài đặt|Hoàn tất|Đóng|Đang cài đặt|Cài đặt hoàn tất|Cài đặt thất bại|Duyệt…|Chọn thư mục cài đặt|Nhập đường dẫn hoặc nhấn “Duyệt…”|Vui lòng chấp nhận giấy phép trước|Hook rời trang thất bại; đã chặn cài đặt|Người dùng đã hủy cài đặt|Quá trình cài đặt đã kết thúc|Không thể khởi động trình cài đặt: |Không có backend giao diện nào.|Ngôn ngữ|Nhấn “Hoàn tất” để đóng trình cài đặt.",
            "el|Ελληνικά|Greek|Πίσω|Άκυρο|Επόμενο|Εγκατάσταση|Τέλος|Κλείσιμο|Εγκατάσταση σε εξέλιξη|Η εγκατάσταση ολοκληρώθηκε|Η εγκατάσταση απέτυχε|Αναζήτηση…|Επιλέξτε φάκελο εγκατάστασης|Πληκτρολογήστε διαδρομή ή κάντε κλικ στο «Αναζήτηση…»|Αποδεχτείτε πρώτα την άδεια χρήσης|Το hook εξόδου σελίδας απέτυχε· η εγκατάσταση μπλοκαρίστηκε|Η εγκατάσταση ακυρώθηκε από τον χρήστη|Η διαδικασία εγκατάστασης έληξε|Αποτυχία εκκίνησης του προγράμματος εγκατάστασης: |Δεν υπάρχει διαθέσιμο UI backend.|Γλώσσα|Κάντε κλικ στο «Τέλος» για να κλείσετε το πρόγραμμα εγκατάστασης.",
            "sv|Svenska|Swedish|Tillbaka|Avbryt|Nästa|Installera|Klart|Stäng|Installerar|Installationen klar|Installationen misslyckades|Bläddra…|Välj installationsmapp|Ange en sökväg eller klicka på ”Bläddra…”|Acceptera licensen först|Sidans avgångskrok misslyckades; installationen blockerad|Installationen avbröts av användaren|Installationsprocessen avslutad|Kunde inte starta installationsprogrammet: |Ingen UI-backend tillgänglig.|Språk|Klicka på ”Klart” för att stänga installationsprogrammet.",
            "cs|Čeština|Czech|Zpět|Zrušit|Další|Nainstalovat|Dokončit|Zavřít|Probíhá instalace|Instalace dokončena|Instalace selhala|Procházet…|Vyberte složku instalace|Zadejte cestu nebo klikněte na „Procházet…“|Nejprve přijměte licenci|Hook opuštění stránky selhal; instalace zablokována|Instalace zrušena uživatelem|Proces instalace skončil|Instalátor se nepodařilo spustit: |Není dostupný žádný UI backend.|Jazyk|Klikněte na „Dokončit“ pro zavření instalátoru.",
            "da|Dansk|Danish|Tilbage|Annuller|Næste|Installer|Færdig|Luk|Installerer|Installationen er fuldført|Installationen mislykkedes|Gennemse…|Vælg installationsmappe|Angiv en sti eller klik på ”Gennemse…”|Accepter licensen først|Side-afgangshook mislykkedes; installation blokeret|Installationen annulleret af brugeren|Installationsprocessen afsluttet|Kunne ikke starte installationsprogrammet: |Ingen UI-backend tilgængelig.|Sprog|Klik på ”Færdig” for at lukke installationsprogrammet.",
            "fi|Suomi|Finnish|Takaisin|Peruuta|Seuraava|Asenna|Valmis|Sulje|Asennus käynnissä|Asennus valmis|Asennus epäonnistui|Selaa…|Valitse asennuskansio|Kirjoita polku tai napsauta ”Selaa…”|Hyväksy lisenssi ensin|Sivun poistumiskoukku epäonnistui; asennus estetty|Käyttäjä peruutti asennuksen|Asennusprosessi päättyi|Asennusohjelman käynnistys epäonnistui: |UI-taustajärjestelmää ei ole käytettävissä.|Kieli|Napsauta ”Valmis” sulkeaksesi asennusohjelman.",
            "uk|Українська|Ukrainian|Назад|Скасувати|Далі|Встановити|Готово|Закрити|Виконується встановлення|Встановлення завершено|Встановлення не вдалося|Огляд…|Виберіть папку встановлення|Введіть шлях або натисніть «Огляд…»|Спочатку прийміть ліцензійну угоду|Обробник виходу зі сторінки не працює; встановлення заблоковано|Встановлення скасовано користувачем|Процес встановлення завершено|Не вдалося запустити інсталятор: |Немає доступного UI-бекенду.|Мова|Натисніть «Готово», щоб закрити інсталятор."
        };

        private static readonly List<ScLanguageInfo> _languages = new List<ScLanguageInfo>();
        private static readonly Dictionary<string, string> _en = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, Dictionary<string, string> > _builtin =
            new Dictionary<string, Dictionary<string, string> >(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, Dictionary<string, string> > _project =
            new Dictionary<string, Dictionary<string, string> >(StringComparer.OrdinalIgnoreCase);
        private static string _current = DefaultCode;

        public static event EventHandler LanguageChanged;

        static ScLocalization()
        {
            foreach (string row in Rows)
            {
                string[] parts = row.Split('|');
                if (parts.Length < 4) continue;
                string code = parts[0];
                _languages.Add(new ScLanguageInfo(code, parts[1], parts[2]));
                Dictionary<string, string> dict =
                    new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < Keys.Length && i + 3 < parts.Length; i++) dict[Keys[i]] = parts[i + 3];
                _builtin[code] = dict;
                if (string.Equals(code, "en", StringComparison.OrdinalIgnoreCase)) CopyInto(dict, _en);
            }
        }

        private static void CopyInto(Dictionary<string, string> src, Dictionary<string, string> dst)
        {
            foreach (KeyValuePair<string, string> kv in src) dst[kv.Key] = kv.Value;
        }

        /// <summary>内置可选语言清单（24 种宿主文案），供 Studio 新增语种时选取代码。</summary>
        public static IList<ScLanguageInfo> Languages { get { return _languages; } }

        /// <summary>Issue #18：所有宿主文案 key（供 i18n.check 逐语校验）。返回副本防外部改动。</summary>
        public static string[] AllKeys { get { return (string[])Keys.Clone(); } }

        /// <summary>
        /// Issue #18：取某语言的原始译文（不经回退、不切换当前语种）。
        /// 返回 null 表示该语言缺该 key 或语言不存在——供 i18n.check 判定缺失。
        /// </summary>
        public static string Raw(string key, string code)
        {
            if (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(code)) return null;
            Dictionary<string, string> dict;
            string value;
            if (_builtin.TryGetValue(code, out dict) && dict.TryGetValue(key, out value)
                && !string.IsNullOrEmpty(value)) return value;
            if (_project.TryGetValue(code, out dict) && dict.TryGetValue(key, out value)
                && !string.IsNullOrEmpty(value)) return value;
            return null;
        }

        /// <summary>
        /// 工程实际支持的语言：直接由工程 I18N 表的语种键推导——Studio「多语言」页新增/删除语种，
        /// 安装器下拉即刻跟随，不再由宿主硬塞一份写死的清单。工程未配置翻译时回退内置清单，
        /// 保证旧工程仍有语言入口。
        /// </summary>
        public static IList<ScLanguageInfo> SupportedLanguages
        {
            get
            {
                if (_project.Count == 0) return _languages;
                List<string> codes = new List<string>(_project.Keys);
                codes.Sort(StringComparer.OrdinalIgnoreCase);
                List<ScLanguageInfo> result = new List<ScLanguageInfo>();
                foreach (string code in codes) result.Add(LanguageInfoFor(code));
                return result;
            }
        }

        /// <summary>按代码取展示信息：内置语种用其本地名，自定义语种回退代码本身。</summary>
        public static ScLanguageInfo LanguageInfoFor(string code)
        {
            string normalized = Normalize(code);
            foreach (ScLanguageInfo info in _languages)
                if (string.Equals(info.Code, normalized, StringComparison.OrdinalIgnoreCase)) return info;
            return new ScLanguageInfo(normalized, normalized, normalized);
        }

        public static string CurrentCode { get { return _current; } }

        /// <summary>切换语种；未知代码返回 false 且保持原语种（宽容降级）。</summary>
        public static bool SetLanguage(string code)
        {
            if (string.IsNullOrEmpty(code)) return false;
            string normalized = Normalize(code);
            if (!_builtin.ContainsKey(normalized) && !_project.ContainsKey(normalized)) return false;
            if (string.Equals(normalized, _current, StringComparison.OrdinalIgnoreCase)) return true;
            _current = normalized;
            try { Thread.CurrentThread.CurrentUICulture = new CultureInfo(normalized); }
            catch (Exception) { /* 非 BCL 语言代码只影响格式化，不阻断安装 */ }
            EventHandler h = LanguageChanged;
            if (h != null) h(null, EventArgs.Empty);
            return true;
        }

        private static string Normalize(string code)
        {
            string c = code.Trim();
            foreach (ScLanguageInfo info in _languages)
                if (string.Equals(info.Code, c, StringComparison.OrdinalIgnoreCase)) return info.Code;
            return c;
        }

        /// <summary>
        /// Issue #29：按 UI 文化名推断最接近的支持语种。
        /// 规则：精确匹配 → zh-Hant→zh-TW / zh-Hans→zh-CN → 两字符 language code 匹配 → 回落 DefaultCode。
        /// 纯函数（接受 culture name 字符串），便于单测与启动时调用。
        /// </summary>
        public static string DetectPreferredCode(string cultureName)
        {
            if (string.IsNullOrEmpty(cultureName)) return DefaultCode;
            string c = cultureName.Trim();
            // 1) 精确匹配
            foreach (ScLanguageInfo info in _languages)
                if (string.Equals(info.Code, c, StringComparison.OrdinalIgnoreCase)) return info.Code;
            // 2) 中文特殊映射
            if (c.StartsWith("zh-Hant", StringComparison.OrdinalIgnoreCase) ||
                c.StartsWith("zh-TW", StringComparison.OrdinalIgnoreCase) ||
                c.StartsWith("zh-HK", StringComparison.OrdinalIgnoreCase)) return "zh-TW";
            if (c.StartsWith("zh", StringComparison.OrdinalIgnoreCase)) return "zh-CN";
            // 3) 两字符 language code（如 en-US → en）
            int dash = c.IndexOf('-');
            string lang = dash > 0 ? c.Substring(0, dash) : c;
            foreach (ScLanguageInfo info in _languages)
                if (string.Equals(info.Code, lang, StringComparison.OrdinalIgnoreCase)) return info.Code;
            // 4) pt-PT → pt-BR 之类同语系兜底
            foreach (ScLanguageInfo info in _languages)
                if (info.Code.Length >= 2 && string.Equals(info.Code.Substring(0, 2), lang, StringComparison.OrdinalIgnoreCase))
                    return info.Code;
            return DefaultCode;
        }

        /// <summary>Issue #29：按当前线程 UI 文化自动设置语种。显式语种（/LANG=、工程默认）应在之后覆盖。</summary>
        public static void AutoDetectFromCurrentUICulture()
        {
            try
            {
                string code = DetectPreferredCode(CultureInfo.CurrentUICulture.Name);
                SetLanguage(code);
            }
            catch (Exception) { /* 探测失败保持默认，绝不阻断启动 */ }
        }

        /// <summary>宿主文案查表：工程覆盖 → 内置当前语种 → 内置英语 → 键名（永不返回空）。</summary>
        public static string T(string key)
        {
            if (string.IsNullOrEmpty(key)) return string.Empty;
            string value;
            Dictionary<string, string> project;
            if (_project.TryGetValue(_current, out project) && project.TryGetValue(key, out value) &&
                !string.IsNullOrEmpty(value)) return value;
            Dictionary<string, string> builtin;
            if (_builtin.TryGetValue(_current, out builtin) && builtin.TryGetValue(key, out value) &&
                !string.IsNullOrEmpty(value)) return value;
            if (_en.TryGetValue(key, out value)) return value;
            return key;
        }

        /// <summary>
        /// 设计页整句翻译：只替换当前工程 I18N 表内精确匹配的句子，未收录的原样返回。
        /// 顺序：当前语种 → en → 原文。
        /// </summary>
        public static string Translate(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            string value;
            Dictionary<string, string> table;
            if (_project.TryGetValue(_current, out table) && table.TryGetValue(text, out value) &&
                !string.IsNullOrEmpty(value)) return value;
            Dictionary<string, string> en;
            if (_project.TryGetValue("en", out en) && en.TryGetValue(text, out value) &&
                !string.IsNullOrEmpty(value)) return value;
            return text;
        }

        /// <summary>装载出包内 I18N 区段：{"en":{"中文原文":"English text"},...}。</summary>
        public static void LoadProjectTable(string json)
        {
            ClearProjectTable();
            if (string.IsNullOrEmpty(json)) return;
            try
            {
                JsonValue root = JsonParser.Parse(json);
                if (root == null || root.Kind != JsonValue.JsonKind.Object) return;
                foreach (KeyValuePair<string, JsonValue> kv in root.ObjectValue)
                {
                    if (kv.Value == null || kv.Value.Kind != JsonValue.JsonKind.Object) continue;
                    string code = Normalize(kv.Key);
                    Dictionary<string, string> table;
                    if (!_project.TryGetValue(code, out table))
                    {
                        table = new Dictionary<string, string>(StringComparer.Ordinal);
                        _project[code] = table;
                    }
                    foreach (KeyValuePair<string, JsonValue> pair in kv.Value.ObjectValue)
                        if (pair.Value != null && pair.Value.Kind == JsonValue.JsonKind.String)
                            table[pair.Key] = pair.Value.StringValue;
                }
            }
            catch (Exception) { /* 翻译表损坏时保留内置词表，不阻断安装 */ }
        }

        public static void ClearProjectTable() { _project.Clear(); }

        private static string PreferencePath
        {
            get
            {
                string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (string.IsNullOrEmpty(root)) root = Path.GetTempPath();
                return Path.Combine(root, "SetupCraft", "language.txt");
            }
        }

        /// <summary>读取上次选择的语言（bootstrap /LANG=xx 优先级更高，由 SetupRuntime 覆盖）。</summary>
        public static void LoadUserPreference()
        {
            try
            {
                if (File.Exists(PreferencePath))
                {
                    string code = File.ReadAllText(PreferencePath).Trim();
                    if (!string.IsNullOrEmpty(code)) SetLanguage(code);
                }
            }
            catch (Exception) { }
        }

        public static void SaveUserPreference()
        {
            try
            {
                string path = PreferencePath;
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(path, CurrentCode, new System.Text.UTF8Encoding(false));
            }
            catch (Exception) { }
        }
    }
}
