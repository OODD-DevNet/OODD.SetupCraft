using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace SetupCraft.Core.Install
{
    /// <summary>
    /// 追加式事务日志（§7.2）。每条记录含序号、动作 id、幂等键、阶段(Intent/Done/...)、
    /// 结果、以及 HMAC(前序哈希) 链 —— 篡改 1 字节即拒，可检测断尾（崩溃恢复）。
    /// 状态机：Prepared →(写头)→ Executing →(每动作 Intent/Done)→ Committed(写 Commit)；
    ///          失败/取消/崩溃 → RollingBack → RolledBack / Failed(保留 Journal)。
    /// net40、零 UI 依赖、同步。
    /// </summary>
    public sealed class Journal : IDisposable
    {
        public sealed class Entry
        {
            public long Seq { get; set; }
            public string Phase { get; set; }
            public string ActionId { get; set; }
            public string IdempotencyKey { get; set; }
            public string Result { get; set; }
            public string Chain { get; set; } // 本条 HMAC
        }

        private readonly string _path;
        private StreamWriter _writer;
        private string _chain;
        private long _seq;
        private bool _committed;

        public string Path { get { return _path; } }
        public bool Committed { get { return _committed; } }
        public long Sequence { get { return _seq; } }

        public Journal(string path)
        {
            if (path == null) throw new ArgumentNullException("path");
            _path = path;
            _chain = StartupChain();
        }

        private static string StartupChain()
        {
            // 链起点固定，保证确定性
            return Sha256Hex("setupcraft-journal-v1");
        }

        private static string Sha256Hex(string text)
        {
            using (SHA256 sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(text));
                StringBuilder sb = new StringBuilder();
                foreach (byte b in hash) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        public void Open()
        {
            string dir = System.IO.Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
            _writer = new StreamWriter(new FileStream(_path, FileMode.Create, FileAccess.Write, FileShare.Read), new UTF8Encoding(false));
            WriteEntry("HEAD", "", "", "plan-accepted");
        }

        /// <summary>
        /// 续装模式：以追加方式打开已有 Journal，恢复 HMAC 链与序号，不覆盖历史。
        /// 前置条件：文件存在且 Inspect 校验通过（链完整）。崩溃后调用，配合跳过已完成步骤实现断点续装。
        /// </summary>
        public void Resume()
        {
            if (!File.Exists(_path)) { Open(); return; }
            string[] lines = File.ReadAllLines(_path);
            string chain = StartupChain();
            long seq = 0;
            foreach (string line in lines)
            {
                if (string.IsNullOrEmpty(line)) continue;
                string[] f = line.Split('|');
                if (f.Length != 7) throw new JournalTamperException("字段数不足");
                string payload = f[0] + "|" + f[1] + "|" + f[2] + "|" + f[3] + "|" + f[4] + "|" + f[5];
                if (!string.Equals(f[5], chain, StringComparison.Ordinal))
                    throw new JournalTamperException("HMAC 链断裂（前序哈希不匹配）");
                if (!string.Equals(Hmac(payload), f[6], StringComparison.Ordinal))
                    throw new JournalTamperException("HMAC 不匹配（可能遭篡改）");
                chain = f[6];
                seq = long.Parse(f[0], CultureInfo.InvariantCulture);
            }
            _chain = chain;
            _seq = seq;
            _writer = new StreamWriter(new FileStream(_path, FileMode.Append, FileAccess.Write, FileShare.Read), new UTF8Encoding(false));
            WriteEntry("RESUME", "", "", "plan-resumed");
        }

        private Entry WriteEntry(string phase, string actionId, string idempotency, string result)
        {
            _seq++;
            string payload = _seq.ToString(CultureInfo.InvariantCulture) + "|" + phase + "|" + actionId +
                             "|" + idempotency + "|" + result + "|" + _chain;
            string hmac = Hmac(payload);
            Entry e = new Entry
            {
                Seq = _seq, Phase = phase, ActionId = actionId,
                IdempotencyKey = idempotency, Result = result, Chain = hmac
            };
            if (_writer != null)
            {
                _writer.WriteLine(payload + "|" + hmac);
                _writer.Flush(); // 每条落盘：崩溃后最多丢最后一条
            }
            _chain = hmac;
            return e;
        }

        private static string Hmac(string payload)
        {
            byte[] key = Encoding.UTF8.GetBytes("setupcraft-journal-key-v1");
            using (HMACSHA256 h = new HMACSHA256(key))
            {
                byte[] bytes = h.ComputeHash(Encoding.UTF8.GetBytes(payload));
                StringBuilder sb = new StringBuilder();
                foreach (byte b in bytes) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        public Entry Intent(string actionId, string idempotency) { return WriteEntry("INTENT", actionId, idempotency, ""); }
        public Entry Done(string actionId, string idempotency) { return WriteEntry("DONE", actionId, idempotency, "ok"); }
        public Entry Fail(string actionId, string idempotency, string reason) { return WriteEntry("FAIL", actionId, idempotency, reason); }
        public Entry Rollback(string actionId, string idempotency, string result) { return WriteEntry("ROLLBACK", actionId, idempotency, result); }
        public Entry Commit()
        {
            _committed = true;
            return WriteEntry("COMMIT", "", "", "ok");
        }

        public void Dispose()
        {
            if (_writer != null) { _writer.Flush(); _writer.Dispose(); _writer = null; }
        }

        /// <summary>
        /// 读取并校验已有 Journal：返回最后阶段。篡改（HMAC 不匹配）抛 JournalTamperException。
        /// 用于崩溃恢复：若最后阶段不是 COMMIT → 需要回滚。
        /// </summary>
        public static JournalState Inspect(string path)
        {
            JournalState state = new JournalState();
            if (!File.Exists(path)) { state.Exists = false; state.Phase = "NONE"; return state; }
            string[] lines = File.ReadAllLines(path);
            string chain = StartupChain();
            string lastPhase = "NONE";
            foreach (string line in lines)
            {
                if (string.IsNullOrEmpty(line)) continue;
                string[] f = line.Split('|');
                // 写入格式：seq|phase|actionId|idempotency|result|prevChain|hmac （7 段）
                if (f.Length != 7) throw new JournalTamperException("字段数不足");
                string payload = f[0] + "|" + f[1] + "|" + f[2] + "|" + f[3] + "|" + f[4] + "|" + f[5];
                // f[5] 是写入时的前序哈希，必须与当前链一致（检测断尾/重排）
                if (!string.Equals(f[5], chain, StringComparison.Ordinal))
                    throw new JournalTamperException("HMAC 链断裂（前序哈希不匹配）");
                string expect = Hmac(payload);
                if (!string.Equals(expect, f[6], StringComparison.Ordinal))
                    throw new JournalTamperException("HMAC 不匹配（可能遭篡改）");
                chain = f[6];
                lastPhase = f[1];
                // 收集已成功完成的幂等键，供崩溃续装跳过
                if (f[1] == "DONE" && !string.IsNullOrEmpty(f[3])) state.CompletedKeys.Add(f[3]);
            }
            state.Exists = true;
            state.Phase = lastPhase;
            state.Commited = lastPhase == "COMMIT";
            return state;
        }

        public sealed class JournalState
        {
            public JournalState() { CompletedKeys = new HashSet<string>(StringComparer.Ordinal); }
            public bool Exists { get; set; }
            public string Phase { get; set; }
            public bool Commited { get; set; }
            /// <summary>已 DONE 的幂等键集合（崩溃续装据此跳过已完成动作）。</summary>
            public HashSet<string> CompletedKeys { get; set; }
        }
    }

    public sealed class JournalTamperException : Exception
    {
        public JournalTamperException(string msg) : base(msg) { }
    }
}
