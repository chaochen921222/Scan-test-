using System;
using System.IO;
using System.Net;
using System.Collections.Generic;
using Microsoft.Win32;

public class VulnerableCode
{
    [cite_start]// 地雷 1: 靜態集合 (違反無狀態原則) [cite: 12]
    private static List<string> _userCache = new List<string>();

    public void ProcessData()
    {
        [cite_start]// 地雷 2: 絕對路徑 [cite: 4]
        string logPath = "C:\\Logs\\app.log";

        [cite_start]// 地雷 3: 本地檔案寫入 [cite: 13]
        File.WriteAllText(logPath, "Starting process...");

        [cite_start]// 地雷 4: 時區依賴 (應改用 UtcNow) [cite: 23, 24]
        var currentTime = DateTime.Now;

        [cite_start]// 地雷 5: 硬編碼網路連線 (localhost) 
        string serverUrl = "http://localhost:5000/api";

        [cite_start]// 地雷 6: 硬編碼 IP 位址 [cite: 14, 18]
        string dbIp = "127.0.0.1";

        [cite_start]// 地雷 7: Windows 註冊表調用 (Linux 不支援) [cite: 6]
        var key = Registry.LocalMachine.OpenSubKey("Software\\MyApp");

        [cite_start]// 地雷 8: 伺服器標識綁定 [cite: 14]
        string hostName = Dns.GetHostName();

        [cite_start]// 地雷 9: Session 狀態存取 (違反 Stateless) [cite: 12]
        // 註：這通常在 Web 專案中，這裡模擬語法
        // Session["UserId"] = "123"; 

        [cite_start]// 地雷 10: 執行緒資源限制 [cite: 26]
        System.Threading.Thread.Sleep(1000); 
    }
}