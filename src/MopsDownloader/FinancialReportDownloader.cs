using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace MopsDownloader
{
    /// <summary>
    /// 下載財務報告書 (mtype=A)，下載中文版合併財報；該季無合併財報時改抓個別財報
    /// 最新年度下載全部季別，非最新年度只下載第四季
    /// </summary>
    public class FinancialReportDownloader
    {
        private static readonly Dictionary<string, int> QuarterMap = new Dictionary<string, int>
        {
            { "第一季", 1 },
            { "第二季", 2 },
            { "第三季", 3 },
            { "第四季", 4 },
        };

        private readonly TwseDocClient _client;

        public FinancialReportDownloader(TwseDocClient client)
        {
            _client = client;
        }

        /// <summary>
        /// 下載指定股票、年度的各季中文版財報 (合併優先，無合併改抓個別)
        /// </summary>
        /// <param name="coId">股票代號</param>
        /// <param name="year">西元年度 (查詢網站時轉為民國年，檔名使用西元年)</param>
        /// <param name="outputDir">輸出資料夾</param>
        /// <param name="overwrite">檔案已存在時是否覆寫</param>
        /// <param name="isLatest">是否為最新年度：是則下載全部季別，否則只下載第四季</param>
        /// <returns>應下載的季別是否全部成功 (或已存在)；查無資料或任一季失敗時為 false</returns>
        public async Task<bool> DownloadAsync(string coId, int year, string outputDir, bool overwrite, bool isLatest)
        {
            Console.WriteLine("[財報] {0} {1} 年 查詢中...", coId, year);

            var entries = await _client.GetListAsync(coId, TwseDocClient.ToRocYear(year), "A");

            Console.WriteLine(isLatest
                ? "  {0} 年為最新年度，下載全部季別"
                : "  {0} 年非最新年度，只下載第四季", year);

            var targets = entries
                .Where(e => e.CoId == coId)
                .Where(e => IsChineseConsolidated(e) || IsChineseIndividual(e))
                .Select(e => new
                {
                    Entry = e,
                    Quarter = GetQuarter(e.DataYear),
                    IsConsolidated = IsChineseConsolidated(e),
                })
                .Where(x => x.Quarter > 0)
                .Where(x => isLatest || x.Quarter == 4)
                // 逐季判斷：合併優先，無合併才用個別；同類若有多筆，取最後上傳者
                .GroupBy(x => x.Quarter)
                .Select(g => g
                    .OrderBy(x => x.IsConsolidated)
                    .ThenBy(x => x.Entry.UploadDate, StringComparer.Ordinal)
                    .Last())
                .OrderBy(x => x.Quarter)
                .ToList();

            if (targets.Count == 0)
            {
                Console.WriteLine(isLatest
                    ? "[財報] {0} {1} 年 查無中文版合併或個別財報"
                    : "[財報] {0} {1} 年 查無第四季中文版合併或個別財報", coId, year);
                return false;
            }

            var count = 0;
            foreach (var t in targets)
            {
                var suffix = t.Quarter == 4 ? "Y" : "Q" + t.Quarter;
                var ext = Path.GetExtension(t.Entry.FileName);
                var destName = string.Format("{0}_{1}{2}{3}", coId, year, suffix, ext);
                var destPath = Path.Combine(outputDir, destName);

                if (!t.IsConsolidated)
                {
                    Console.WriteLine("  第{0}季無合併財報，改抓個別財報", "一二三四"[t.Quarter - 1]);
                }

                if (await DownloadOneAsync(t.Entry, destPath, overwrite))
                {
                    count++;
                }
            }

            var failed = targets.Count - count;
            if (failed > 0)
            {
                Console.WriteLine("[財報] {0} {1} 年 有 {2} 份下載失敗", coId, year, failed);
            }

            return failed == 0;
        }

        private async Task<bool> DownloadOneAsync(DocEntry entry, string destPath, bool overwrite)
        {
            if (File.Exists(destPath) && !overwrite)
            {
                Console.WriteLine("  略過 (已存在) {0}", Path.GetFileName(destPath));
                return true;
            }

            try
            {
                Console.Write("  下載 {0} -> {1} ... ", entry.FileName, Path.GetFileName(destPath));
                await _client.DownloadAsync(entry, destPath);
                Console.WriteLine("完成");
                return true;
            }
            catch (Exception ex)
            {
                Console.WriteLine("失敗");
                Console.Error.WriteLine("  " + ex.Message);
                return false;
            }
        }

        /// <summary>
        /// 中文版合併財報：說明含「合併」且不含「英文」(例如「IFRSs合併財報」)
        /// </summary>
        private static bool IsChineseConsolidated(DocEntry e)
        {
            return e.Description.Contains("合併")
                && !e.Description.Contains("英文");
        }

        /// <summary>
        /// 中文版個別財報：說明含「個別」且不含「英文」(例如「IFRSs個別財報」)
        /// 無子公司、不需編製合併財報的公司適用；與合併財報並存的「個體財報」不在此列
        /// </summary>
        private static bool IsChineseIndividual(DocEntry e)
        {
            return e.Description.Contains("個別")
                && !e.Description.Contains("英文");
        }

        /// <summary>
        /// 由「115 年 第一季」取得季別，無法判斷時回傳 0
        /// </summary>
        private static int GetQuarter(string dataYear)
        {
            foreach (var kv in QuarterMap)
            {
                if (dataYear.Contains(kv.Key))
                {
                    return kv.Value;
                }
            }
            return 0;
        }
    }
}
