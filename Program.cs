using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ContainerScanner
{
    public class CloudNativeWalker : CSharpSyntaxWalker
    {
        public List<string> Logs = new List<string>();
        public int CurrentFileErrorCount = 0;
        private string _currentFile = "";

        // --- 新增旗標：記錄此檔案的標題是否已印出過 ---
        private bool _headerPrinted = false;

        public void SetCurrentFile(string fileName)
        {
            _currentFile = fileName;
            CurrentFileErrorCount = 0;
            _headerPrinted = false; // 換新檔案時，重置旗標
        }

        private void ReportViolation(string ruleName, string suggestion, SyntaxNode node)
        {
            CurrentFileErrorCount++;
            var lineSpan = node.GetLocation().GetLineSpan();
            string codeSnippet = node.ToString().Trim();

            // 1. 寫入記憶體 (保持結構化，方便後續讀取檔案)
            string logMsg = $"檔案: {_currentFile} | [風險] {ruleName}\n" +
                            $"    位置: 第 {lineSpan.StartLinePosition.Line + 1} 行\n" +
                            $"    代碼: {codeSnippet}\n" +
                            $"    建議: {suggestion}\n" +
                            "--------------------------------------------------\n";
            Logs.Add(logMsg);

            // 2. 顯示在終端機

            // --- 邏輯調整：如果這個檔案還沒印過標題，就印出一次 ---
            if (!_headerPrinted)
            {
                Console.WriteLine();
                Console.ForegroundColor = ConsoleColor.White;
                Console.BackgroundColor = ConsoleColor.DarkBlue; // 稍微加個底色讓檔案名稱更明顯
                Console.WriteLine($" 📂 檔案：{_currentFile} ");
                Console.ResetColor();
                _headerPrinted = true; // 設為 true，下次同檔案的報錯就不會再印這行
            }

            // 風險標題 (紅字)
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine($"    [!!!] 第 {lineSpan.StartLinePosition.Line + 1} 行 - 發現風險：{ruleName}");
            Console.ResetColor();

            // 關鍵代碼 (灰色)
            Console.ForegroundColor = ConsoleColor.Gray;
            Console.WriteLine($"        >>> 代碼: {codeSnippet}");
            Console.ResetColor();

            // 修復建議 (黃字)
            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.WriteLine($"        建議: {suggestion}");
            Console.ResetColor();

            Console.WriteLine("    --------------------------------------------------");
        }

        // ... 後續的 Visit 方法保持不變 ...

        // =========================================================
        //  Level 2 語法分析邏輯 (對應 PDF 規範)
        // =========================================================

        // 1. 偵測方法呼叫 (檔案 I/O, 執行緒, 伺服器標識)
        public override void VisitInvocationExpression(InvocationExpressionSyntax node)
        {
            var expression = node.Expression.ToString();

            // 檔案系統依賴
            if (expression.Contains("File.Write") || expression.Contains("StreamWriter") || expression.Contains("File.Append"))
                ReportViolation("本地檔案寫入行為", "容器磁碟是暫時性的。請改用雲端物件儲存（如 GCS/S3）或掛載 Persistent Volume。", node);

            // 伺服器標識依賴
            if (expression.Contains("Dns.GetHostName") || expression.Contains("GetHostAddress"))
                ReportViolation("伺服器標識依賴", "容器環境中 IP 與 HostName 隨時會變動。請改用 Service Name 或環境變數進行服務發現。", node);

            // 執行緒阻塞
            if (expression.Contains("Thread.Sleep"))
                ReportViolation("執行緒阻塞 (Thread.Sleep)", "這會影響容器的並發處理能力。請改用 Task.Delay 搭配 async/await。", node);

            base.VisitInvocationExpression(node);
        }

        // 2. 偵測成員存取 (Windows 組件, 時區, 背景服務)
        public override void VisitMemberAccessExpression(MemberAccessExpressionSyntax node)
        {
            var memberName = node.ToString();

            // Windows 作業系統相依性
            if (memberName.Contains("Registry") || memberName.Contains("ServiceBase") || memberName.Contains("ServiceController"))
                ReportViolation("Windows 專屬組件依賴", "Linux 容器不支援 Registry 與 Windows Service。請改用環境變數(ENV) 或 Sidecar 模式。", node);

            // 時區依賴
            if (memberName == "DateTime.Now")
                ReportViolation("本地時區依賴 (DateTime.Now)", "容器預設為 UTC。請統一改用 DateTime.UtcNow，由前端或 API 層再轉換時區。", node);

            // 狀態管理風險
            if (memberName.Contains("Session") || memberName.Contains("HttpRuntime.Cache"))
                ReportViolation("本地狀態/快取存儲", "容器化應遵循無狀態(Stateless)原則。請改用 Redis 或 Memcached 進行分散式快取。", node);

            // 環境變數依賴 (機器名稱)
            if (memberName.Contains("Environment.MachineName"))
                ReportViolation("伺服器名稱依賴", "容器 ID 經常變動，不應作為業務邏輯依賴。", node);

            base.VisitMemberAccessExpression(node);
        }

        // 3. 偵測字串常數 (絕對路徑, 硬編碼連線)
        public override void VisitLiteralExpression(LiteralExpressionSyntax node)
        {
            if (node.IsKind(SyntaxKind.StringLiteralExpression))
            {
                var text = node.Token.ValueText;
                // 絕對路徑 (支援 C:\ 或 D:\)
                if (Regex.IsMatch(text, @"^[a-zA-Z]:\\"))
                    ReportViolation("Windows 絕對路徑", "Linux 容器無 C:/D: 槽。請改用 Path.Combine 或相對路徑。", node);

                // 硬編碼連線 (拆分字串避開工具自檢)
                if (text.Contains("local" + "host") || text.Contains("127.0." + "0.1"))
                    ReportViolation("硬編碼網路連線", "硬編碼位址無法在雲端動態擴展。請將連線資訊移至 appsettings.json 或環境變數中。", node);
            }
            base.VisitLiteralExpression(node);
        }

        // 4. 偵測靜態集合 (無狀態化重點 - 包含 List, Dictionary, Concurrent)
        public override void VisitVariableDeclaration(VariableDeclarationSyntax node)
        {
            if (node.Parent is FieldDeclarationSyntax field && field.Modifiers.Any(SyntaxKind.StaticKeyword))
            {
                var type = node.Type.ToString();
                if (type.Contains("List") || type.Contains("Dictionary") || type.Contains("Collection") || type.Contains("Concurrent"))
                {
                    ReportViolation("靜態記憶體狀態儲存 (Static State)", "容器重啟後記憶體資料會消失。請改用 Redis 或資料庫儲存這類共用狀態。", node);
                }
            }
            base.VisitVariableDeclaration(node);
        }

        // 5. 偵測物件建立 (連線管理, 手動執行緒)
        public override void VisitObjectCreationExpression(ObjectCreationExpressionSyntax node)
        {
            var typeName = node.Type.ToString();
            if (typeName == "HttpClient")
                ReportViolation("HttpClient 連線管理", "頻繁建立 HttpClient 會導致 Socket 耗盡 (SNAT Port Exhaustion)。請改用 IHttpClientFactory。", node);

            if (typeName == "Thread")
                ReportViolation("手動建立執行緒 (Thread)", "在容器中應由 Runtime 管理執行緒池。請改用 Task.Run 或 async/await。", node);

            base.VisitObjectCreationExpression(node);
        }
    }

    class Program
    {
        static void Main(string[] args)
        {
            // 設定輸出編碼，避免中文亂碼
            Console.OutputEncoding = System.Text.Encoding.UTF8;

            Console.ForegroundColor = ConsoleColor.Cyan;
            Console.WriteLine("==============================");
            Console.WriteLine("   容器化遷移規範完整掃描器   ");
            Console.WriteLine("==============================");
            Console.ResetColor();

            // 1. 取得掃描路徑
            Console.WriteLine("請輸入要掃描的專案資料夾路徑 [預設為: /data]：");
            string input = Console.ReadLine() ?? "";

            // 支援指令參數傳入 (如果未來要自動化)
            if (args.Length > 0) input = args[0];

            string targetPath = string.IsNullOrWhiteSpace(input) ? "/data" : input;

            // 2. 驗證路徑
            if (!Directory.Exists(targetPath))
            {
                Console.ForegroundColor = ConsoleColor.Red;
                Console.WriteLine($"[錯誤] 找不到路徑: {targetPath}");
                Console.WriteLine("提示：如果是使用 Docker，請確認是否有加上 -v \"$(pwd):/data\" 參數。");
                Console.ResetColor();
                return;
            }

            Console.WriteLine($"目標路徑: {targetPath}");
            Console.WriteLine("正在分析專案結構...\n");

            // 3. 取得所有 .cs 檔案
            var files = Directory.GetFiles(targetPath, "*.cs", SearchOption.AllDirectories);
            var walker = new CloudNativeWalker();

            foreach (var file in files)
            {
                // 排除編譯暫存檔 (跨平台寫法，同時檢查 /obj/ 和 \obj\)
                string normalizedPath = file.ToLower().Replace("\\", "/");
                if (normalizedPath.Contains("/obj/") || normalizedPath.Contains("/bin/")) continue;

                // 排除掃描器自己的程式碼
                if (Path.GetFileName(file) == "Program.cs") continue;

                // --- 修改點：先印出正在掃描的檔名 (不換行) ---
                Console.Write($"🔍 正在掃描: {Path.GetFileName(file)} ... ");
                walker.SetCurrentFile(Path.GetFileName(file));

                try
                {
                    string code = File.ReadAllText(file);
                    SyntaxTree tree = CSharpSyntaxTree.ParseText(code);
                    walker.Visit(tree.GetRoot());

                    // --- 修改點：掃描完單一檔案後，檢查有沒有發現錯誤 ---
                    if (walker.CurrentFileErrorCount == 0)
                    {
                        // 如果沒錯誤，印出綠色的 [OK]
                        Console.ForegroundColor = ConsoleColor.Green;
                        Console.WriteLine("[OK]");
                        Console.ResetColor();
                    }
                    else
                    {
                        // 如果有錯誤，印出紅色的 [發現風險]
                        Console.ForegroundColor = ConsoleColor.Red;
                        Console.WriteLine($"[發現 {walker.CurrentFileErrorCount} 個風險]");
                        Console.ResetColor();
                    }
                }
                catch (IOException)
                {
                    Console.ForegroundColor = ConsoleColor.Yellow;
                    Console.WriteLine("[⚠️略過] (檔案被佔用)");
                    Console.ResetColor();
                }
                catch (Exception ex)
                {
                    Console.ForegroundColor = ConsoleColor.Red;
                    Console.WriteLine($"[錯誤] ({ex.Message})");
                    Console.ResetColor();
                }
            }

            // 4. 總結報告
            Console.WriteLine("\n==================================================");
            if (walker.Logs.Count > 0)
            {
                string reportPath = Path.Combine(targetPath, "ScanReport.txt");
                File.WriteAllLines(reportPath, walker.Logs);

                Console.ForegroundColor = ConsoleColor.Yellow;
                Console.WriteLine($"[!] 掃描完成：共發現 {walker.Logs.Count} 處潛在風險。");
                Console.ResetColor();
                Console.WriteLine($"詳細改善報告已儲存至：{reportPath}");

                // 設定 ExitCode = 1，代表有風險 (適合 CI/CD 阻擋)
                Environment.ExitCode = 1;
            }
            else
            {
                // 就算沒錯誤，也會顯示這段，讓使用者知道掃描是真的跑完了
                Console.ForegroundColor = ConsoleColor.Green;
                Console.WriteLine("[Pass] 恭喜！未發現違反容器化規範的項目。");
                Console.ResetColor();
                Console.WriteLine($"已掃描 {files.Length} 個檔案。");


                // 設定 ExitCode = 0，代表成功
                Environment.ExitCode = 0;
            }
            Console.WriteLine("==================================================");
        }
    }

}