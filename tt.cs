cat <<EOF > AllInOneVulnerable.cs
using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.ServiceProcess; // Windows 服務
using System.Web; // 模擬舊版 ASP.NET

namespace LegacyMonolith
{
    // [風險 4] 靜態集合：容器重啟後資料會消失
    public class GlobalState
    {
        public static List<string> UserCache = new List<string>(); 
        public static Dictionary<int, string> SessionStore = new Dictionary<int, string>();
        public static ConcurrentDictionary<string, int> RequestCounts = new ConcurrentDictionary<string, int>();
    }

    public class LegacyService
    {
        // [風險 5] HttpClient 沒有使用 Factory：導致 Socket 耗盡
        private HttpClient _client = new HttpClient();

        public void ProcessData()
        {
            // [風險 2] 本地時區依賴：容器應使用 UTC
            var currentTime = DateTime.Now;

            // [風險 2] 伺服器名稱依賴：容器 ID 是隨機的
            var serverId = Environment.MachineName;

            // [風險 1] 伺服器 IP 依賴
            var ip = Dns.GetHostName();

            // [風險 3] 硬編碼連線資訊
            string dbHost = "localhost";
            string apiIp = "127.0.0.1";
            string connectionString = "Server=192.168.1.10;Database=LegacyDB;";

            // [風險 2] Windows 登錄檔依賴：Linux 容器不支援
            var config = Microsoft.Win32.Registry.GetValue("HKEY_LOCAL_MACHINE\\SOFTWARE\\MyApp", "Config", null);

            // [風險 2] Windows 服務依賴
            ServiceController sc = new ServiceController("Spooler");

            // [風險 1] 執行緒阻塞：影響容器併發效能
            Thread.Sleep(5000);

            // [風險 5] 手動建立執行緒：應由 Runtime 管理
            new Thread(() => {
                Console.WriteLine("Background work...");
            }).Start();
        }

        public void SaveLog(string message)
        {
            // [風險 3] Windows 絕對路徑：Linux 沒有 C 槽
            string logPath = "C:\\Logs\\app.log";
            string backupPath = @"D:\Backups\data.bak";

            // [風險 1] 本地檔案寫入：容器重啟後檔案遺失
            File.WriteAllText(logPath, message);

            using (StreamWriter sw = new StreamWriter(backupPath))
            {
                sw.WriteLine(message);
            }

            File.AppendAllText("temp.txt", "Log entry");
        }

        public void WebMethod()
        {
            // [風險 2] 本地 Session/Cache 依賴：無法水平擴展
            var user = HttpContext.Current.Session["CurrentUser"];
            HttpRuntime.Cache.Insert("key", "value");
        }
    }
}
EOF