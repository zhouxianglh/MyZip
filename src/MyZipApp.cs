// MyZip - 单文件图片/视频压缩工具
// .NET Framework 4.x + WPF，系统自带编译器构建，无需第三方运行时。
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml;
using Microsoft.Win32;
using Path = System.IO.Path;

namespace MyZip
{
    internal static class Pal
    {
        public static readonly Brush Bg = F(Color.FromRgb(0xF5, 0xF7, 0xFB));
        public static readonly Brush Card = F(Colors.White);
        public static readonly Brush Border = F(Color.FromRgb(0xE8, 0xED, 0xF5));
        public static readonly Brush Accent = F(Color.FromRgb(0x4D, 0x6B, 0xFE));
        public static readonly Brush AccentSoft = F(Color.FromRgb(0xEE, 0xF3, 0xFF));
        public static readonly Brush AccentBorder = F(Color.FromRgb(0xC9, 0xD6, 0xFF));
        public static readonly Brush Text1 = F(Color.FromRgb(0x1D, 0x21, 0x29));
        public static readonly Brush Text2 = F(Color.FromRgb(0x4E, 0x59, 0x69));
        public static readonly Brush Text3 = F(Color.FromRgb(0x86, 0x90, 0x9C));
        public static readonly Brush Green = F(Color.FromRgb(0x00, 0x9A, 0x29));
        public static readonly Brush GreenSoft = F(Color.FromRgb(0xE8, 0xF8, 0xEC));
        public static readonly Brush Orange = F(Color.FromRgb(0xD4, 0x6B, 0x08));
        public static readonly Brush OrangeSoft = F(Color.FromRgb(0xFF, 0xF7, 0xE8));
        public static readonly Brush OrangeBorder = F(Color.FromRgb(0xFF, 0xCF, 0x8B));
        public static readonly Brush Red = F(Color.FromRgb(0xF5, 0x3F, 0x3F));
        public static readonly Brush RedSoft = F(Color.FromRgb(0xFD, 0xEC, 0xEC));

        public static SolidColorBrush F(Color c)
        {
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }
    }

    internal class AppConfig
    {
        public string FfmpegPath = "";
        public string OutputMode = "source";
        public string OutputDir = "";
        public bool SkipIfLarger = true;

        public static string ConfigDir
        {
            get
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MyZip");
                try
                {
                    if (!Directory.Exists(dir))
                    {
                        string oldDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MediaSlim");
                        string oldConfig = Path.Combine(oldDir, "config.ini");
                        if (File.Exists(oldConfig))
                        {
                            Directory.CreateDirectory(dir);
                            File.Copy(oldConfig, Path.Combine(dir, "config.ini"), true);
                        }
                    }
                }
                catch { }
                return dir;
            }
        }
        public static string ConfigFile { get { return Path.Combine(ConfigDir, "config.ini"); } }

        public static AppConfig Load()
        {
            var c = new AppConfig();
            try
            {
                if (File.Exists(ConfigFile))
                {
                    foreach (var raw in File.ReadAllLines(ConfigFile, Encoding.UTF8))
                    {
                        var line = raw.Trim();
                        if (line.Length == 0 || line.StartsWith("#")) continue;
                        var eq = line.IndexOf('=');
                        if (eq <= 0) continue;
                        var k = line.Substring(0, eq).Trim();
                        var v = line.Substring(eq + 1).Trim();
                        if (k == "ffmpeg") c.FfmpegPath = v;
                        else if (k == "outputMode") c.OutputMode = v;
                        else if (k == "outputDir") c.OutputDir = v;
                        else if (k == "skipIfLarger") c.SkipIfLarger = (v != "0" && !v.Equals("false", StringComparison.OrdinalIgnoreCase));
                    }
                }
            }
            catch { }
            return c;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(ConfigDir);
                var sb = new StringBuilder();
                sb.AppendLine("ffmpeg=" + (FfmpegPath ?? ""));
                sb.AppendLine("outputMode=" + OutputMode);
                sb.AppendLine("outputDir=" + (OutputDir ?? ""));
                sb.AppendLine("skipIfLarger=" + (SkipIfLarger ? "1" : "0"));
                File.WriteAllText(ConfigFile, sb.ToString(), new UTF8Encoding(false));
            }
            catch { }
        }
    }

    // ---------- 真实格式识别 ----------
    internal static class FormatDetect
    {
        // 读取文件头魔数，返回 JPEG/PNG/WEBP/GIF/BMP/TIFF/MP4/MKV/AVI/FLV/TS/UNKNOWN
        public static string Sniff(string path)
        {
            try
            {
                byte[] b = new byte[16];
                using (var fs = File.OpenRead(path))
                {
                    int n = fs.Read(b, 0, 16);
                    if (n < 4) return "UNKNOWN";
                }
                if (b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47) return "PNG";
                if (b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) return "JPEG";
                if (b[0] == (byte)'G' && b[1] == (byte)'I' && b[2] == (byte)'F') return "GIF";
                if (b[0] == (byte)'B' && b[1] == (byte)'M') return "BMP";
                if ((b[0] == (byte)'I' && b[1] == (byte)'I' && b[2] == 0x2A && b[3] == 0x00) ||
                    (b[0] == (byte)'M' && b[1] == (byte)'M' && b[2] == 0x00 && b[3] == 0x2A)) return "TIFF";
                if (b[0] == (byte)'R' && b[1] == (byte)'I' && b[2] == (byte)'F' && b[3] == (byte)'F' &&
                    b[8] == (byte)'W' && b[9] == (byte)'E' && b[10] == (byte)'B' && b[11] == (byte)'P') return "WEBP";
                if (b[0] == (byte)'R' && b[1] == (byte)'I' && b[2] == (byte)'F' && b[3] == (byte)'F' &&
                    b[8] == (byte)'A' && b[9] == (byte)'V' && b[10] == (byte)'I' && b[11] == (byte)' ') return "AVI";
                if (b[4] == (byte)'f' && b[5] == (byte)'t' && b[6] == (byte)'y' && b[7] == (byte)'p') return "MP4";
                if (b[0] == 0x1A && b[1] == 0x45 && b[2] == 0xDF && b[3] == 0xA3) return "MKV";
                if (b[0] == (byte)'F' && b[1] == (byte)'L' && b[2] == (byte)'V') return "FLV";
                if (b[0] == 0x47 && b[1] == 0x40) return "TS";
                return "UNKNOWN";
            }
            catch { return "UNKNOWN"; }
        }

        public static string ExtFamily(string ext)
        {
            ext = (ext ?? "").ToLowerInvariant();
            if (ext == ".jpg" || ext == ".jpeg") return "JPEG";
            if (ext == ".png") return "PNG";
            if (ext == ".webp") return "WEBP";
            if (ext == ".gif") return "GIF";
            if (ext == ".bmp") return "BMP";
            if (ext == ".tif" || ext == ".tiff") return "TIFF";
            if (ext == ".mp4" || ext == ".m4v") return "MP4";
            if (ext == ".mov") return "MOV";
            if (ext == ".mkv") return "MKV";
            if (ext == ".webm") return "WEBM";
            if (ext == ".avi") return "AVI";
            if (ext == ".flv") return "FLV";
            if (ext == ".ts") return "TS";
            if (ext == ".wmv") return "WMV";
            if (ext == ".mpg" || ext == ".mpeg") return "MPEG";
            if (ext == ".3gp") return "3GP";
            return "";
        }

        public static bool IsImageFamily(string f)
        {
            return f == "JPEG" || f == "PNG" || f == "WEBP" || f == "GIF" || f == "BMP" || f == "TIFF";
        }
        public static bool IsVideoFamily(string f)
        {
            return f == "MP4" || f == "MOV" || f == "MKV" || f == "WEBM" || f == "AVI" ||
                   f == "FLV" || f == "TS" || f == "WMV" || f == "MPEG" || f == "3GP";
        }

        public static string VideoCodecLabel(string c)
        {
            switch ((c ?? "").ToLowerInvariant())
            {
                case "h264": return "H.264/AVC";
                case "hevc":
                case "h265": return "H.265/HEVC";
                case "vp9": return "VP9";
                case "vp8": return "VP8";
                case "av1": return "AV1";
                case "mpeg4": return "MPEG-4";
                case "wmv3": return "WMV";
                default: return string.IsNullOrEmpty(c) ? "" : c.ToUpperInvariant();
            }
        }

        public static string ImageCodecLabel(string c)
        {
            switch ((c ?? "").ToLowerInvariant())
            {
                case "mjpeg":
                case "jpeg": return "JPEG";
                case "png": return "PNG";
                case "webp": return "WebP";
                case "gif": return "GIF";
                case "bmp": return "BMP";
                case "tiff": return "TIFF";
                default: return string.IsNullOrEmpty(c) ? "" : c.ToUpperInvariant();
            }
        }
    }

    internal class MediaEngine
    {
        public string Ffmpeg;
        public string Ffprobe;
        public bool HasX265;
        public bool HasNvenc;
        public bool HasQsv;
        public bool HasAmf;
        public bool HasMfHevc;
        public bool HasWebp;

        // 运行时实测可用的 HEVC 硬件后端：nvenc / qsv / amf / mf；空表示不可用。
        public static string WorkingHevcHw = "";
        public static string HwNote = "正在检测 GPU / CPU 编码器…";
        public static string NvencIssue = "";
        public static string QsvIssue = "";
        public static string MfIssue = "";

        public static string NormalizeExe(string p, string exeName)
        {
            if (string.IsNullOrWhiteSpace(p)) return null;
            p = p.Trim().Trim('"');
            try
            {
                if (Directory.Exists(p))
                {
                    var c1 = Path.Combine(p, "bin", exeName);
                    var c2 = Path.Combine(p, exeName);
                    if (File.Exists(c1)) return c1;
                    if (File.Exists(c2)) return c2;
                    return null;
                }
                if (File.Exists(p))
                {
                    if (string.Equals(Path.GetFileName(p), exeName, StringComparison.OrdinalIgnoreCase))
                        return p;
                    var bin = Path.Combine(Path.GetDirectoryName(p), exeName);
                    if (File.Exists(bin)) return bin;
                }
            }
            catch { }
            return null;
        }

        public static string FindFfmpeg(string configured)
        {
            var n = NormalizeExe(configured, "ffmpeg.exe");
            if (n != null) return n;

            try
            {
                string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                string[] local = {
                    Path.Combine(baseDir, "ffmpeg.exe"),
                    Path.Combine(baseDir, "ffmpeg", "bin", "ffmpeg.exe"),
                    Path.Combine(baseDir, "tools", "ffmpeg", "bin", "ffmpeg.exe"),
                    Path.Combine(baseDir, "bin", "ffmpeg.exe")
                };
                foreach (var c in local) if (File.Exists(c)) return c;
            }
            catch { }

            string[] candidates = {
                @"D:\Program Files\ffmpeg-9.1-essentials_build\bin\ffmpeg.exe",
                @"D:\Program Files\ffmpeg\bin\ffmpeg.exe",
                @"C:\ffmpeg\bin\ffmpeg.exe",
                @"C:\Program Files\ffmpeg\bin\ffmpeg.exe"
            };
            foreach (var c in candidates) if (File.Exists(c)) return c;

            try
            {
                var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
                foreach (var dir in pathEnv.Split(';'))
                {
                    if (string.IsNullOrWhiteSpace(dir)) continue;
                    var f = Path.Combine(dir.Trim(), "ffmpeg.exe");
                    if (File.Exists(f)) return f;
                }
            }
            catch { }
            return null;
        }

        public void DetectEncoders()
        {
            HasX265 = false; HasNvenc = false; HasQsv = false; HasAmf = false; HasMfHevc = false; HasWebp = false;
            WorkingHevcHw = "";
            NvencIssue = ""; QsvIssue = ""; MfIssue = "";
            Ffprobe = null;
            if (Ffmpeg == null)
            {
                HwNote = "未找到 ffmpeg，无法检测编码器。";
                return;
            }
            try
            {
                var output = RunCapture(Ffmpeg, "-hide_banner -encoders", 8000) ?? "";
                HasX265 = output.Contains(" libx265 ");
                bool nvencCompiled = output.Contains(" hevc_nvenc ");
                bool qsvCompiled = output.Contains(" hevc_qsv ");
                bool amfCompiled = output.Contains(" hevc_amf ");
                bool mfCompiled = output.Contains(" hevc_mf ");
                HasWebp = output.Contains(" libwebp ");

                // 列表中存在不代表当前显卡驱动/运行时可用，逐个编码短片段实测。
                string detail = "";
                if (nvencCompiled) HasNvenc = TestEncoder("hevc_nvenc", out detail);
                if (!HasNvenc && nvencCompiled) NvencIssue = ShortEncoderIssue(detail, "NVIDIA NVENC 当前不可用");

                if (qsvCompiled) HasQsv = TestEncoder("hevc_qsv", out detail);
                if (!HasQsv && qsvCompiled) QsvIssue = ShortEncoderIssue(detail, "Intel Quick Sync 当前不可用");

                if (amfCompiled) HasAmf = TestEncoder("hevc_amf", out detail);

                if (mfCompiled) HasMfHevc = TestEncoder("hevc_mf", out detail);
                if (!HasMfHevc && mfCompiled) MfIssue = ShortEncoderIssue(detail, "Windows Media Foundation HEVC 硬件编码当前不可用");

                if (HasNvenc) WorkingHevcHw = "nvenc";
                else if (HasQsv) WorkingHevcHw = "qsv";
                else if (HasAmf) WorkingHevcHw = "amf";
                else if (HasMfHevc) WorkingHevcHw = "mf";

                var notes = new List<string>();
                if (WorkingHevcHw == "nvenc") notes.Add("已启用 NVIDIA NVENC 硬件编码。");
                else if (WorkingHevcHw == "qsv") notes.Add("已启用 Intel Quick Sync 硬件编码。");
                else if (WorkingHevcHw == "amf") notes.Add("已启用 AMD AMF 硬件编码。");
                else if (WorkingHevcHw == "mf") notes.Add("已启用 Windows Media Foundation GPU 硬件 HEVC 编码（D3D11）。");
                else
                {
                    if (nvencCompiled || qsvCompiled || amfCompiled || mfCompiled)
                        notes.Add("检测到硬件编码器，但当前显卡驱动/ffmpeg/系统视频扩展未全部就绪，本次默认使用 CPU；可尝试手动选择其他编码后端，或更新驱动/ffmpeg 后重试。");
                    else
                        notes.Add("当前 ffmpeg 未提供可用 GPU HEVC 编码器，将使用 CPU 多线程编码。");
                }

                var optionalHw = new List<string>();
                if (HasNvenc && WorkingHevcHw != "nvenc") optionalHw.Add("NVENC");
                if (HasQsv && WorkingHevcHw != "qsv") optionalHw.Add("Quick Sync");
                if (HasAmf && WorkingHevcHw != "amf") optionalHw.Add("AMF");
                if (HasMfHevc && WorkingHevcHw != "mf") optionalHw.Add("Media Foundation GPU");
                if (optionalHw.Count > 0)
                    notes.Add("也可在“视频编码”中手动选择：" + string.Join("、", optionalHw.ToArray()) + "。");

                if (!string.IsNullOrEmpty(NvencIssue) && WorkingHevcHw != "nvenc") notes.Add(NvencIssue + "。");
                if (!string.IsNullOrEmpty(QsvIssue) && WorkingHevcHw != "qsv") notes.Add(QsvIssue + "。");
                if (!string.IsNullOrEmpty(MfIssue) && string.IsNullOrEmpty(WorkingHevcHw)) notes.Add(MfIssue + "。");

                notes.Add("CPU 逻辑核心 " + Environment.ProcessorCount + " 个，libx265/libx264 自动多线程。");
                HwNote = string.Join(" ", notes.ToArray());
            }
            catch (Exception ex)
            {
                HwNote = "编码器检测失败：" + ex.Message;
            }
            try
            {
                Ffprobe = Path.Combine(Path.GetDirectoryName(Ffmpeg), "ffprobe.exe");
                if (!File.Exists(Ffprobe)) Ffprobe = null;
            }
            catch { }
        }

        private bool TestEncoder(string encoder, out string detail)
        {
            detail = "";
            try
            {
                // 使用动态图案编码多帧；单帧黑场可能让部分硬件编码器延迟初始化而误判。
                // MediaFoundation 强制硬件编码时必须通过 D3D11 硬件帧输入。
                string args;
                if (encoder == "hevc_mf")
                {
                    args = "-hide_banner -loglevel error -init_hw_device d3d11va=hw " +
                           "-f lavfi -i testsrc=size=640x360:rate=30:duration=0.5 " +
                           "-vf format=nv12,hwupload -c:v hevc_mf -hw_encoding 1 " +
                           "-rate_control quality -quality 74 -f null -";
                }
                else
                {
                    args = "-hide_banner -loglevel error -f lavfi -i testsrc=size=640x360:rate=30:duration=0.5 " +
                           "-vf format=yuv420p -c:v " + encoder + " -b:v 2M -f null -";
                }

                int exitCode;
                var output = RunCapture(Ffmpeg, args, 20000, out exitCode) ?? "";
                detail = output;
                if (exitCode != 0 || HasEncoderError(output)) return false;
                return true;
            }
            catch (Exception ex)
            {
                detail = ex.Message;
                return false;
            }
        }

        private static bool HasEncoderError(string output)
        {
            if (string.IsNullOrEmpty(output)) return false;
            return output.Contains("Error while opening encoder") ||
                   output.Contains("Cannot load") ||
                   output.Contains("not supported") ||
                   output.Contains("No usable") ||
                   output.Contains("initialization failed") ||
                   output.Contains("Function not implemented") ||
                   output.Contains("Generic error") ||
                   output.Contains("failed processing input") ||
                   output.Contains("Error submitting") ||
                   output.Contains("Could not open encoder") ||
                   output.Contains("format negotiation failed") ||
                   output.Contains("Conversion failed");
        }

        private static string ShortEncoderIssue(string output, string fallback)
        {
            if (string.IsNullOrEmpty(output)) return fallback;
            string[] lines = output.Replace("\r", "\n").Split('\n');
            for (int i = lines.Length - 1; i >= 0; i--)
            {
                string line = lines[i].Trim();
                if (line.Length == 0) continue;
                if (line.Contains("minimum required") || line.Contains("Cannot load") ||
                    line.Contains("Error querying encoder params") || line.Contains("format negotiation failed") ||
                    line.Contains("Function not implemented") || line.Contains("Generic error") ||
                    line.Contains("Driver does not support") || line.Contains("not supported"))
                {
                    line = System.Text.RegularExpressions.Regex.Replace(line, @"\[[^\]]+\]\s*", "");
                    if (line.Length > 180) line = line.Substring(0, 180) + "…";
                    return fallback + "：" + line;
                }
            }
            return fallback;
        }

        public static bool IsHardwareBackend(string backend)
        {
            return backend == "nvenc" || backend == "qsv" || backend == "amf" || backend == "mf";
        }

        public static int MfQuality(FileItem it)
        {
            int crf = it == null ? 26 : it.Crf;
            int q = (int)Math.Round(100 - (crf - 18) * 3.0);
            if (q < 45) q = 45;
            if (q > 95) q = 95;
            return q;
        }

        // 把界面选项解析成实际编码后端。forceBackend 用于 GPU 失败后回退 CPU。
        public static string ResolveBackend(FileItem it, string forceBackend = null)
        {
            if (!string.IsNullOrEmpty(forceBackend)) return forceBackend;
            string e = it == null ? "" : (it.VideoEncoder ?? "");
            if (e.Contains("NVENC")) return "nvenc";
            if (e.Contains("Quick Sync") || e.Contains("QSV") || e.Contains("Intel")) return "qsv";
            if (e.Contains("AMF") || e.Contains("AMD")) return "amf";
            if (e.Contains("Media Foundation") || e.Contains("MF GPU")) return "mf";
            if (e.Contains("H.264") || e.Contains("libx264")) return "x264";
            if (e.Contains("libx265") || e.Contains("软件")) return "x265";
            // 自动：优先实测可用 GPU，否则 CPU。
            return string.IsNullOrEmpty(WorkingHevcHw) ? "x265" : WorkingHevcHw;
        }

        public static string BackendLabel(string backend)
        {
            switch (backend)
            {
                case "nvenc": return "HEVC NVENC 硬件编码";
                case "qsv": return "HEVC Quick Sync 硬件编码";
                case "amf": return "HEVC AMF 硬件编码";
                case "mf": return "HEVC Media Foundation GPU 硬件编码";
                case "x264": return "H.264 兼容软件编码";
                default: return "HEVC/H.265 软件编码";
            }
        }

        public static string RunCapture(string exe, string args, int timeoutMs)
        {
            int exitCode;
            return RunCapture(exe, args, timeoutMs, out exitCode);
        }

        public static string RunCapture(string exe, string args, int timeoutMs, out int exitCode)
        {
            exitCode = -1;
            var psi = new ProcessStartInfo(exe, args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            using (var p = Process.Start(psi))
            {
                var ot = p.StandardOutput.ReadToEndAsync();
                var et = p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit(timeoutMs))
                {
                    try { p.Kill(); } catch { }
                    return null;
                }
                exitCode = p.ExitCode;
                string o = ot.GetAwaiter().GetResult();
                string e = et.GetAwaiter().GetResult();
                return (o ?? "") + "\n" + (e ?? "");
            }
        }

        public void Probe(FileItem it)
        {
            it.Width = 0; it.Height = 0; it.Duration = 0; it.Fps = 0;
            it.Codec = ""; it.PixFmt = ""; it.AudioCodec = ""; it.FormatName = "";
            it.AudioSampleRate = 0; it.AudioChannels = 0; it.Bitrate = 0; it.AudioBitrate = 0;
            it.HasAudio = false;

            if (Ffprobe != null)
            {
                try
                {
                    var args = "-v error -print_format xml -show_format -show_streams " + Q(it.Path);
                    var xml = RunCapture(Ffprobe, args, 15000);
                    if (!string.IsNullOrWhiteSpace(xml) && xml.Contains("<ffprobe"))
                    {
                        var doc = new XmlDocument();
                        doc.LoadXml(xml);
                        foreach (XmlNode s in doc.GetElementsByTagName("stream"))
                        {
                            var type = Attr(s, "codec_type");
                            if (type == "video" && it.Width == 0)
                            {
                                int w, h;
                                int.TryParse(Attr(s, "width"), out w);
                                int.TryParse(Attr(s, "height"), out h);
                                it.Width = w; it.Height = h;
                                it.Codec = Attr(s, "codec_name");
                                it.PixFmt = Attr(s, "pix_fmt");
                                it.Fps = ParseFps(Attr(s, "r_frame_rate"));
                                double d;
                                if (double.TryParse(Attr(s, "duration"), NumberStyles.Any, CultureInfo.InvariantCulture, out d))
                                    it.Duration = d;
                                long br;
                                if (long.TryParse(Attr(s, "bit_rate"), out br)) it.Bitrate = br;
                            }
                            else if (type == "audio" && string.IsNullOrEmpty(it.AudioCodec))
                            {
                                it.HasAudio = true;
                                it.AudioCodec = Attr(s, "codec_name");
                                int sr, ch;
                                int.TryParse(Attr(s, "sample_rate"), out sr);
                                int.TryParse(Attr(s, "channels"), out ch);
                                it.AudioSampleRate = sr;
                                it.AudioChannels = ch;
                                long ab;
                                long.TryParse(Attr(s, "bit_rate"), out ab);
                                it.AudioBitrate = ab;
                            }
                        }
                        var fmts = doc.GetElementsByTagName("format");
                        if (fmts.Count > 0)
                        {
                            it.FormatName = Attr(fmts[0], "format_name");
                            double d;
                            if (double.TryParse(Attr(fmts[0], "duration"), NumberStyles.Any, CultureInfo.InvariantCulture, out d) && d > 0)
                                it.Duration = d;
                            long br;
                            if (long.TryParse(Attr(fmts[0], "bit_rate"), out br) && br > 0)
                                it.Bitrate = br;
                        }
                    }
                }
                catch { }
            }

            // 图片尺寸兜底：GDI（不支持 WebP 时忽略，ffmpeg 通常已给出）
            if (!it.IsVideo && (it.Width <= 0 || it.Height <= 0))
            {
                try
                {
                    using (var img = System.Drawing.Image.FromFile(it.Path))
                    {
                        it.Width = img.Width;
                        it.Height = img.Height;
                        if (string.IsNullOrEmpty(it.Codec))
                        {
                            var fmt = img.RawFormat;
                            if (fmt.Equals(System.Drawing.Imaging.ImageFormat.Jpeg)) it.Codec = "mjpeg";
                            else if (fmt.Equals(System.Drawing.Imaging.ImageFormat.Png)) it.Codec = "png";
                            else if (fmt.Equals(System.Drawing.Imaging.ImageFormat.Gif)) it.Codec = "gif";
                            else if (fmt.Equals(System.Drawing.Imaging.ImageFormat.Bmp)) it.Codec = "bmp";
                            else if (fmt.Equals(System.Drawing.Imaging.ImageFormat.Tiff)) it.Codec = "tiff";
                        }
                    }
                }
                catch { }
            }
            if (it.Fps <= 0 && it.IsVideo) it.Fps = 30;
        }

        private static string Attr(XmlNode n, string name)
        {
            if (n == null || n.Attributes == null) return "";
            var a = n.Attributes[name];
            return a == null ? "" : a.Value;
        }

        private static double ParseFps(string fr)
        {
            try
            {
                if (string.IsNullOrEmpty(fr)) return 0;
                var parts = fr.Split('/');
                if (parts.Length == 2)
                {
                    double a = double.Parse(parts[0], CultureInfo.InvariantCulture);
                    double b = double.Parse(parts[1], CultureInfo.InvariantCulture);
                    if (b > 0) return a / b;
                }
                return double.Parse(fr, CultureInfo.InvariantCulture);
            }
            catch { return 0; }
        }

        // 统一用 ffmpeg 生成缩略图，兼容 WebP；视频取前段画面。输出 PNG 保留透明通道。
        public void MakeThumb(FileItem it)
        {
            if (Ffmpeg == null) return;
            string tmp = Path.Combine(Path.GetTempPath(), "myzip_thumb_" + Guid.NewGuid().ToString("N") + ".png");
            try
            {
                string vf = it.IsVideo
                    ? "scale=320:-2"
                    : "scale=320:320:force_original_aspect_ratio=decrease";
                string seek = "";
                if (it.IsVideo)
                {
                    double t = it.Duration > 0 ? Math.Min(it.Duration * 0.1, 3.0) : 1.0;
                    seek = "-ss " + t.ToString("0.0", CultureInfo.InvariantCulture) + " ";
                }
                var args = "-y " + seek + "-i " + Q(it.Path) + " -frames:v 1 -vf " + Q(vf) +
                           " -loglevel error " + Q(tmp);
                RunCapture(Ffmpeg, args, 20000);
                if (File.Exists(tmp) && new FileInfo(tmp).Length > 0)
                    it.Thumb = LoadImage(tmp);
            }
            catch { }
            finally { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } }

            if (it.Thumb == null && !it.IsVideo)
                it.Thumb = LoadImageGdi(it.Path);
        }

        private static ImageSource LoadImage(string path)
        {
            try
            {
                var bi = new BitmapImage();
                bi.BeginInit();
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                bi.UriSource = new Uri(path, UriKind.Absolute);
                bi.EndInit();
                bi.Freeze();
                return bi;
            }
            catch { return null; }
        }

        private static ImageSource LoadImageGdi(string path)
        {
            try
            {
                byte[] bytes;
                using (var src = System.Drawing.Image.FromFile(path))
                {
                    int tw = 320, th = 320;
                    double scale = Math.Min((double)tw / src.Width, (double)th / src.Height);
                    if (scale > 1) scale = 1;
                    int w = Math.Max(1, (int)(src.Width * scale));
                    int h = Math.Max(1, (int)(src.Height * scale));
                    using (var bmp = new System.Drawing.Bitmap(w, h))
                    using (var g = System.Drawing.Graphics.FromImage(bmp))
                    {
                        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                        g.Clear(System.Drawing.Color.White);
                        g.DrawImage(src, 0, 0, w, h);
                        using (var ms = new MemoryStream())
                        {
                            bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
                            bytes = ms.ToArray();
                        }
                    }
                }
                var bi = new BitmapImage();
                using (var ms = new MemoryStream(bytes))
                {
                    bi.BeginInit();
                    bi.CacheOption = BitmapCacheOption.OnLoad;
                    bi.StreamSource = ms;
                    bi.EndInit();
                    bi.Freeze();
                }
                return bi;
            }
            catch { return null; }
        }

        public static string Q(string s)
        {
            if (s == null) return "\"\"";
            return "\"" + s.Replace("\"", "\\\"") + "\"";
        }

        public static bool IsVideoExt(string ext) { return FormatDetect.IsVideoFamily(FormatDetect.ExtFamily(ext)); }
        public static bool IsImageExt(string ext) { return FormatDetect.IsImageFamily(FormatDetect.ExtFamily(ext)); }

        // 真实图片格式族：优先 ffprobe 编码，其次文件头，最后扩展名
        public static string ImageFamily(FileItem it)
        {
            string c = (it.Codec ?? "").ToLowerInvariant();
            if (c == "mjpeg" || c == "jpeg") return "JPEG";
            if (c == "png") return "PNG";
            if (c == "webp") return "WEBP";
            if (c == "gif") return "GIF";
            if (c == "bmp") return "BMP";
            if (c == "tiff") return "TIFF";
            if (!string.IsNullOrEmpty(it.SniffFamily) && FormatDetect.IsImageFamily(it.SniffFamily)) return it.SniffFamily;
            return FormatDetect.ExtFamily(Path.GetExtension(it.Path));
        }

        public static int ImageLongEdge(FileItem it)
        {
            string s = it.MaxEdge ?? "";
            if (s.Contains("4096")) return 4096;
            if (s.Contains("2560")) return 2560;
            if (s.Contains("1920")) return 1920;
            if (s.Contains("原始")) return 0;
            int longEdge = Math.Max(it.Width, it.Height);
            if (longEdge > 4096) return 4096;
            return 0;
        }

        public static int VideoMaxHeight(FileItem it)
        {
            string s = it.MaxHeight ?? "";
            if (s.Contains("2160")) return 2160;
            if (s.Contains("1080")) return 1080;
            if (s.Contains("720")) return 720;
            if (s.Contains("原始")) return 0;
            if (it.Height > 1080) return 1080;
            return 0;
        }

        public static string ResolveImageFormat(FileItem it)
        {
            string f = it.ImgFormat ?? "";
            if (f.Contains("PNG")) return "PNG";
            if (f.Contains("JPG")) return "JPG";
            if (f.Contains("WebP")) return "WEBP";

            string fam = ImageFamily(it);
            if (fam == "JPEG") return "JPG";
            if (fam == "WEBP") return "WEBP";
            if (fam == "PNG")
            {
                bool hasAlpha = (it.PixFmt ?? "").Contains("a");
                if (hasAlpha) return "PNG";
                double bpp = it.Width > 0 && it.Height > 0 ? (double)it.Size / (it.Width * it.Height) : 1;
                if (bpp > 0.55) return "JPG"; // 照片型 PNG
                return "PNG";
            }
            // GIF/BMP/TIFF 等统一转 PNG
            return "PNG";
        }

        public static string OutputExtension(FileItem it)
        {
            if (it.IsVideo) return ".mp4";
            string fmt = ResolveImageFormat(it);
            if (fmt == "JPG") return ".jpg";
            if (fmt == "WEBP") return ".webp";
            return ".png";
        }

        public static string PlanDescription(FileItem it)
        {
            if (it.IsVideo)
            {
                int h = VideoMaxHeight(it);
                string res = h > 0 ? ("高度≤" + h + "p") : "原始分辨率";
                string audio = !it.HasAudio ? "无音轨" :
                    ((it.AudioMode ?? "").Contains("AAC 128") ? "AAC 128k" :
                    (string.Equals(it.AudioCodec, "aac", StringComparison.OrdinalIgnoreCase) ? "音频直接复制" : "AAC 128k"));
                string backend = ResolveBackend(it);
                string quality = backend == "mf" ? ("MF 质量 " + MfQuality(it)) : ("CRF " + it.Crf);
                string speed = MediaEngine.IsHardwareBackend(backend) ? "硬件预设" : PresetToken(it);
                return EncoderName(it) + " · " + quality + " · " + speed + " · " + res + " · " + audio;
            }
            else
            {
                string fmt = ResolveImageFormat(it);
                int edge = ImageLongEdge(it);
                string res = edge > 0 ? ("长边≤" + edge) : "原始分辨率";
                if (fmt == "PNG") return "PNG 无损优化（压缩级别 9） · " + res;
                if (fmt == "WEBP") return "WebP 高质量 Q" + it.Quality + " · " + res;
                return "JPG 高质量 Q" + it.Quality + " · " + res;
            }
        }

        public static string EncoderName(FileItem it)
        {
            return BackendLabel(ResolveBackend(it));
        }

        public static string PresetToken(FileItem it)
        {
            string p = it.Preset ?? "medium";
            if (p.StartsWith("slow")) return "slow";
            if (p.StartsWith("fast")) return "fast";
            return "medium";
        }

        public static List<string> BuildArguments(FileItem it, string outPath, string forceBackend = null)
        {
            string initialBackend = ResolveBackend(it, forceBackend);
            var args = new List<string> { "-y" };
            if (it.IsVideo && initialBackend == "mf")
            {
                args.Add("-init_hw_device");
                args.Add("d3d11va=hw");
            }
            args.Add("-i");
            args.Add(it.Path);
            var filters = new List<string>();

            if (it.IsVideo)
            {
                int maxH = VideoMaxHeight(it);
                if (maxH > 0)
                    filters.Add("scale=-2:trunc(min(ih\\," + maxH.ToString(CultureInfo.InvariantCulture) + ")/2)*2:flags=lanczos");
                filters.Add("pad=ceil(iw/2)*2:ceil(ih/2)*2");
                if (initialBackend == "mf")
                {
                    filters.Add("format=nv12");
                    filters.Add("hwupload");
                }
                else if (initialBackend == "qsv")
                {
                    filters.Add("format=nv12");
                }
                else
                {
                    filters.Add("format=yuv420p");
                }

                args.Add("-map"); args.Add("0:v:0");
                if (it.HasAudio) { args.Add("-map"); args.Add("0:a?"); }
                args.Add("-sn");
                args.Add("-vf"); args.Add(string.Join(",", filters));

                string backend = initialBackend;
                string q = it.Crf.ToString(CultureInfo.InvariantCulture);
                if (backend == "nvenc")
                {
                    args.Add("-c:v"); args.Add("hevc_nvenc");
                    args.Add("-preset"); args.Add("p5");
                    args.Add("-rc"); args.Add("vbr");
                    args.Add("-cq"); args.Add(q);
                    args.Add("-b:v"); args.Add("0");
                    args.Add("-spatial-aq"); args.Add("1");
                }
                else if (backend == "qsv")
                {
                    args.Add("-c:v"); args.Add("hevc_qsv");
                    args.Add("-preset"); args.Add(PresetToken(it) == "slow" ? "slow" : (PresetToken(it) == "fast" ? "veryfast" : "medium"));
                    args.Add("-global_quality"); args.Add(q);
                }
                else if (backend == "amf")
                {
                    args.Add("-c:v"); args.Add("hevc_amf");
                    args.Add("-quality"); args.Add("balanced");
                    args.Add("-rc"); args.Add("cqp");
                    args.Add("-qp_i"); args.Add(q);
                    args.Add("-qp_p"); args.Add(q);
                    args.Add("-qp_b"); args.Add(q);
                }
                else if (backend == "mf")
                {
                    args.Add("-c:v"); args.Add("hevc_mf");
                    args.Add("-hw_encoding"); args.Add("1");
                    args.Add("-rate_control"); args.Add("quality");
                    args.Add("-quality"); args.Add(MfQuality(it).ToString(CultureInfo.InvariantCulture));
                    args.Add("-tag:v"); args.Add("hvc1");
                }
                else if (backend == "x264")
                {
                    args.Add("-c:v"); args.Add("libx264");
                    args.Add("-preset"); args.Add(PresetToken(it));
                    args.Add("-crf"); args.Add(q);
                    args.Add("-threads"); args.Add("0");
                }
                else
                {
                    args.Add("-c:v"); args.Add("libx265");
                    args.Add("-preset"); args.Add(PresetToken(it));
                    args.Add("-crf"); args.Add(q);
                    args.Add("-tag:v"); args.Add("hvc1");
                    args.Add("-threads"); args.Add("0");
                }
                if (backend != "mf" && backend != "qsv")
                {
                    args.Add("-pix_fmt"); args.Add("yuv420p");
                }

                if (it.HasAudio)
                {
                    bool copy = (it.AudioMode ?? "").Contains("自动") &&
                                string.Equals(it.AudioCodec, "aac", StringComparison.OrdinalIgnoreCase);
                    if (copy) { args.Add("-c:a"); args.Add("copy"); }
                    else { args.Add("-c:a"); args.Add("aac"); args.Add("-b:a"); args.Add("128k"); }
                }
                args.Add("-movflags"); args.Add("+faststart");
            }
            else
            {
                string fmt = ResolveImageFormat(it);
                int edge = ImageLongEdge(it);
                if (edge > 0)
                    filters.Add("scale=" + edge + ":" + edge + ":force_original_aspect_ratio=decrease:flags=lanczos");
                if (fmt == "JPG")
                {
                    filters.Add("pad=ceil(iw/2)*2:ceil(ih/2)*2");
                    filters.Add("format=yuv420p");
                }
                if (filters.Count > 0) { args.Add("-vf"); args.Add(string.Join(",", filters)); }

                if (fmt == "PNG")
                {
                    args.Add("-c:v"); args.Add("png");
                    args.Add("-compression_level"); args.Add("9");
                }
                else if (fmt == "WEBP")
                {
                    args.Add("-c:v"); args.Add("libwebp");
                    args.Add("-quality"); args.Add(it.Quality.ToString(CultureInfo.InvariantCulture));
                    args.Add("-method"); args.Add("6");
                }
                else
                {
                    int q = (int)Math.Round(2 + (100 - it.Quality) * 0.20);
                    if (q < 2) q = 2; if (q > 10) q = 10;
                    args.Add("-c:v"); args.Add("mjpeg");
                    args.Add("-q:v"); args.Add(q.ToString(CultureInfo.InvariantCulture));
                }
            }

            args.Add("-progress"); args.Add("pipe:1");
            args.Add("-nostats");
            args.Add(outPath);
            return args;
        }

        public int Encode(FileItem it, string outPath, Action<double> progress, CancellationToken token, StringBuilder log, string forceBackend = null)
        {
            var args = BuildArguments(it, outPath, forceBackend);
            var argLine = string.Join(" ", args.Select(Q));
            if (log != null) log.AppendLine("ffmpeg " + argLine);

            var psi = new ProcessStartInfo(Ffmpeg, argLine)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                WorkingDirectory = Path.GetDirectoryName(it.Path)
            };

            using (var p = new Process())
            {
                p.StartInfo = psi;
                double duration = it.Duration;
                p.OutputDataReceived += (s, e) =>
                {
                    if (string.IsNullOrEmpty(e.Data)) return;
                    try
                    {
                        if (e.Data.StartsWith("out_time_us=") || e.Data.StartsWith("out_time_ms="))
                        {
                            var val = e.Data.Substring(e.Data.IndexOf('=') + 1);
                            long us;
                            if (long.TryParse(val, NumberStyles.Any, CultureInfo.InvariantCulture, out us) && duration > 0)
                            {
                                double frac = (us / 1000000.0) / duration;
                                if (frac < 0) frac = 0; if (frac > 0.995) frac = 0.995;
                                if (progress != null) progress(frac);
                            }
                        }
                    }
                    catch { }
                };
                p.ErrorDataReceived += (s, e) =>
                {
                    if (e.Data != null && log != null)
                    {
                        lock (log) { if (log.Length < 20000) log.AppendLine(e.Data); }
                    }
                };

                p.Start();
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                using (token.Register(() => { try { if (!p.HasExited) p.Kill(); } catch { } }))
                    p.WaitForExit();
                if (progress != null && !token.IsCancellationRequested) progress(1.0);
                return p.ExitCode;
            }
        }
    }

    internal static class Estimator
    {
        public static void Estimate(FileItem it)
        {
            if (it.IsVideo) EstimateVideo(it);
            else EstimateImage(it);
        }

        private static void TargetSize(FileItem it, out int w, out int h)
        {
            w = it.Width; h = it.Height;
            if (w <= 0 || h <= 0) { w = 1920; h = 1080; }
            if (it.IsVideo)
            {
                int maxH = MediaEngine.VideoMaxHeight(it);
                if (maxH > 0 && h > maxH)
                {
                    double s = (double)maxH / h;
                    w = (int)Math.Round(w * s / 2.0) * 2;
                    h = (int)Math.Round(h * s / 2.0) * 2;
                }
            }
            else
            {
                int edge = MediaEngine.ImageLongEdge(it);
                int longEdge = Math.Max(w, h);
                if (edge > 0 && longEdge > edge)
                {
                    double s = (double)edge / longEdge;
                    w = Math.Max(1, (int)(w * s));
                    h = Math.Max(1, (int)(h * s));
                }
            }
        }

        private static void EstimateVideo(FileItem it)
        {
            int w, h;
            TargetSize(it, out w, out h);
            double fps = it.Fps > 0 ? it.Fps : 30;
            double dur = it.Duration;

            string backend = MediaEngine.ResolveBackend(it);
            double bpp, mpixPerSec;
            if (backend == "nvenc")
            {
                bpp = 0.062 * Math.Pow(2, (26 - it.Crf) / 6.0) * 1.12;
                mpixPerSec = 210;
            }
            else if (backend == "qsv")
            {
                bpp = 0.060 * Math.Pow(2, (26 - it.Crf) / 6.0) * 1.10;
                mpixPerSec = 140;
            }
            else if (backend == "amf")
            {
                bpp = 0.062 * Math.Pow(2, (26 - it.Crf) / 6.0) * 1.12;
                mpixPerSec = 120;
            }
            else if (backend == "mf")
            {
                bpp = 0.060 * Math.Pow(2, (26 - it.Crf) / 6.0) * 1.10;
                mpixPerSec = 110;
            }
            else if (backend == "x264")
            {
                bpp = 0.085 * Math.Pow(2, (23 - it.Crf) / 6.0);
                mpixPerSec = 55;
            }
            else
            {
                bpp = 0.046 * Math.Pow(2, (26 - it.Crf) / 6.0);
                mpixPerSec = 18;
                string preset = MediaEngine.PresetToken(it);
                if (preset == "slow") { bpp *= 0.95; mpixPerSec = 9; }
                else if (preset == "fast") { bpp *= 1.04; mpixPerSec = 30; }
            }

            double vBps = w * h * fps * bpp;

            bool audioCopy = it.HasAudio &&
                (it.AudioMode ?? "").Contains("自动") &&
                string.Equals(it.AudioCodec, "aac", StringComparison.OrdinalIgnoreCase);

            if (dur > 0)
            {
                double absBytes = dur * (vBps + (it.HasAudio ? 128000 : 0)) / 8.0;
                double estBytes = absBytes;

                // 以源文件实际体积/码率为锚点，更能反映真实内容复杂度，
                // 避免对已高度压缩的简单画面用通用 bpp 模型严重高估。
                if (it.Size > 0)
                {
                    double audioSrcBytes = 0;
                    if (it.HasAudio)
                    {
                        double aBr = it.AudioBitrate > 0 ? it.AudioBitrate : 96000;
                        audioSrcBytes = aBr * dur / 8.0;
                        double cap = it.Size * 0.5; // 音频估算不超过文件一半
                        if (audioSrcBytes > cap) audioSrcBytes = cap;
                    }
                    double videoSrcBytes = Math.Max(0, it.Size - audioSrcBytes);

                    string sc = (it.Codec ?? "").ToLowerInvariant();
                    bool toH264 = backend == "x264";
                    double codecRatio;
                    int targetDefaultCrf;
                    if (toH264)
                    {
                        targetDefaultCrf = 23;
                        if (sc == "hevc" || sc == "h265") codecRatio = 1.55;
                        else codecRatio = 1.0; // H.264 / 其他转 H.264
                    }
                    else
                    {
                        targetDefaultCrf = 26;
                        if (sc == "hevc" || sc == "h265") codecRatio = 1.0;
                        else if (sc == "vp9" || sc == "av1") codecRatio = 0.92;
                        else if (sc == "h264") codecRatio = 0.62;
                        else codecRatio = 0.58; // mpeg4/wmv 等老编码转 HEVC
                        if (MediaEngine.IsHardwareBackend(backend)) codecRatio *= 1.10;
                    }

                    double crfDev = Math.Pow(2, (targetDefaultCrf - it.Crf) / 6.0);

                    double resFactor = 1.0;
                    if (it.Width > 0 && it.Height > 0)
                    {
                        double area = (double)(w * h) / ((double)it.Width * it.Height);
                        if (area < 1.0) resFactor = Math.Pow(area, 0.9);
                    }

                    double audioOutBytes = 0;
                    if (it.HasAudio)
                        audioOutBytes = audioCopy ? audioSrcBytes : (128000 * dur / 8.0);

                    double anchored = videoSrcBytes * codecRatio * crfDev * resFactor + audioOutBytes;

                    // 锚点模型为主；与绝对模型取较小者作为保守上限，避免异常码率源导致离谱结果。
                    if (anchored > 0) estBytes = Math.Min(anchored, absBytes * 1.6 + it.Size * 0.15);
                }

                it.EstimatedBytes = (long)Math.Max(0, estBytes);
                double encFps = mpixPerSec * 1e6 / Math.Max(1, w * h);
                it.EstimateSeconds = dur * fps / Math.Max(1, encFps);
            }
            else { it.EstimatedBytes = 0; it.EstimateSeconds = 0; }
        }

        private static void EstimateImage(FileItem it)
        {
            int w, h;
            TargetSize(it, out w, out h);
            double px = (double)w * h;
            double areaScale = (it.Width > 0 && it.Height > 0) ? px / ((double)it.Width * it.Height) : 1.0;
            string fam = MediaEngine.ImageFamily(it);
            string fmt = MediaEngine.ResolveImageFormat(it);

            double bytes;
            if (fmt == "PNG")
            {
                if (fam == "PNG" && it.Width > 0) bytes = it.Size * areaScale * 0.92;
                else bytes = px * 0.55;
                it.EstimateSeconds = px / 1e6 * 0.12 + 0.4;
            }
            else if (fmt == "WEBP")
            {
                if (fam == "WEBP")
                {
                    double qf = 0.55 + (it.Quality - 75) / 25.0 * 0.65;
                    bytes = it.Size * areaScale * qf;
                }
                else bytes = px * (0.10 + (it.Quality - 75) / 25.0 * 0.30) * 0.72;
                it.EstimateSeconds = px / 1e6 * 0.08 + 0.35;
            }
            else
            {
                if (fam == "JPEG")
                {
                    double qf = 0.55 + (it.Quality - 75) / 25.0 * 0.65;
                    bytes = it.Size * areaScale * qf;
                }
                else bytes = px * (0.10 + (it.Quality - 75) / 25.0 * 0.32);
                it.EstimateSeconds = px / 1e6 * 0.06 + 0.25;
            }
            it.EstimatedBytes = (long)Math.Max(0, bytes);
        }

        public static string Recommendation(FileItem it)
        {
            string plan = MediaEngine.PlanDescription(it);
            long est = it.EstimatedBytes;
            if (est <= 0)
                return "推荐方案：" + plan + "。文件信息分析中，稍后给出体积估算。";

            double ratio = (double)est / Math.Max(1, it.Size);
            int savePct = (int)Math.Round((1 - ratio) * 100);

            if (it.IsVideo)
            {
                bool alreadyHevc = string.Equals(it.Codec, "hevc", StringComparison.OrdinalIgnoreCase) ||
                                   string.Equals(it.Codec, "h265", StringComparison.OrdinalIgnoreCase);
                int maxH = MediaEngine.VideoMaxHeight(it);
                if (alreadyHevc && maxH == 0 && it.Crf <= 26 && ratio > 0.85)
                    return "推荐方案：" + plan + "。该视频已是 HEVC 且参数较高，重编码收益可能有限；可适当提高 CRF 或限制分辨率。";
                if (savePct >= 10)
                    return "推荐方案：" + plan + "，预计可减小约 " + savePct + "%。估算为粗略值，实际以编码结果为准。";
                if (savePct <= -10)
                    return "当前参数预计体积增大约 " + (-savePct) + "%（粗略估算）。通常因源文件已高度压缩或目标画质更高，建议提高 CRF、降低分辨率后再试。";
                if (savePct >= 0)
                    return "当前方案预计收益较小（约 " + savePct + "%）。可提高 CRF、降低分辨率后再试。";
                return "当前方案预计体积略有增加（约 " + (-savePct) + "%）。可提高 CRF 或降低分辨率后再试。";
            }
            else
            {
                if (savePct >= 5)
                    return "推荐方案：" + plan + "，预计可减小约 " + savePct + "%，并优先保留画面质量。";
                if (savePct < 0)
                    return "当前参数预计不会变小（可能增大 " + (-savePct) + "%）。建议保持原格式或适当降低质量/分辨率。";
                return "当前方案预计收益较小（约 " + Math.Max(0, savePct) + "%），可调整格式或分辨率。";
            }
        }
    }

    internal class FileItem : INotifyPropertyChanged
    {
        public string Path;
        public string Name { get; set; }
        public long Size;
        public bool IsVideo { get; set; }
        public DateTime Modified;
        public string Ext = "";
        public string SniffFamily = "";
        public bool HasAudio = true;

        public int Width, Height;
        public double Duration, Fps;
        public string Codec = "", PixFmt = "", FormatName = "", AudioCodec = "";
        public long Bitrate, AudioBitrate;
        public int AudioSampleRate, AudioChannels;

        private ImageSource _thumb;
        public ImageSource Thumb { get { return _thumb; } set { _thumb = value; OnChanged("Thumb"); OnChanged("HasThumb"); } }
        public bool HasThumb { get { return _thumb != null; } }

        private string _imgFormat = "智能推荐";
        public string ImgFormat { get { return _imgFormat; } set { _imgFormat = value; AfterChanged(); } }
        private int _quality = 92;
        public int Quality { get { return _quality; } set { _quality = value; AfterChanged(); OnChanged("QualityText"); } }
        public string QualityText
        {
            get
            {
                if (_quality >= 95) return _quality + " · 极高画质";
                if (_quality >= 88) return _quality + " · 高质量（推荐）";
                if (_quality >= 80) return _quality + " · 良好";
                return _quality + " · 较小体积";
            }
        }
        private string _maxEdge = "智能推荐";
        public string MaxEdge { get { return _maxEdge; } set { _maxEdge = value; AfterChanged(); } }

        private string _videoEncoder = "自动（优先 GPU，失败回退 CPU）";
        public string VideoEncoder { get { return _videoEncoder; } set { _videoEncoder = value; AfterChanged(); } }
        private int _crf = 26;
        public int Crf { get { return _crf; } set { _crf = value; AfterChanged(); OnChanged("CrfText"); } }
        public string CrfText
        {
            get
            {
                if (_crf <= 22) return "CRF " + _crf + " · 高画质";
                if (_crf <= 27) return "CRF " + _crf + " · 均衡（推荐）";
                if (_crf <= 30) return "CRF " + _crf + " · 较小体积";
                return "CRF " + _crf + " · 最小体积";
            }
        }
        private string _preset = "medium（均衡，推荐）";
        public string Preset { get { return _preset; } set { _preset = value; AfterChanged(); } }
        private string _maxHeight = "智能推荐";
        public string MaxHeight { get { return _maxHeight; } set { _maxHeight = value; AfterChanged(); } }
        private string _audioMode = "自动（AAC 直接复制，否则转 AAC）";
        public string AudioMode { get { return _audioMode; } set { _audioMode = value; AfterChanged(); } }

        public long EstimatedBytes;
        public double EstimateSeconds;

        private string _recommendation = "";
        public string Recommendation { get { return _recommendation; } set { _recommendation = value; OnChanged("Recommendation"); } }
        private string _estSizeText = "—";
        public string EstSizeText { get { return _estSizeText; } set { _estSizeText = value; OnChanged("EstSizeText"); } }
        private string _estRatioText = "";
        public string EstRatioText { get { return _estRatioText; } set { _estRatioText = value; OnChanged("EstRatioText"); } }
        private string _estTimeText = "";
        public string EstTimeText { get { return _estTimeText; } set { _estTimeText = value; OnChanged("EstTimeText"); } }

        private string _statusText = "等待中";
        public string StatusText { get { return _statusText; } set { _statusText = value; OnChanged("StatusText"); } }
        private Brush _statusBrush = Pal.Text3;
        public Brush StatusBrush { get { return _statusBrush; } set { _statusBrush = value; OnChanged("StatusBrush"); } }
        private double _progress;
        public double Progress { get { return _progress; } set { _progress = value; OnChanged("Progress"); } }
        private bool _isRunning;
        public bool IsRunning { get { return _isRunning; } set { _isRunning = value; OnChanged("IsRunning"); } }

        public bool Done;
        public string OutputPath;
        public long OutputSize;

        public event PropertyChangedEventHandler PropertyChanged;
        public void OnChanged(string n)
        {
            var h = PropertyChanged;
            if (h != null) h(this, new PropertyChangedEventArgs(n));
        }

        private void AfterChanged()
        {
            if (Done)
            {
                Done = false; OutputPath = null; OutputSize = 0; Progress = 0;
                SetStatus("参数已修改，可重新压缩", Pal.Text3);
            }
            Recalc();
        }

        public void Recalc()
        {
            try
            {
                Estimator.Estimate(this);
                Recommendation = Estimator.Recommendation(this);
                if (EstimatedBytes > 0)
                {
                    EstSizeText = FormatSize(EstimatedBytes);
                    double ratio = (double)EstimatedBytes / Math.Max(1, Size);
                    int save = (int)Math.Round((1 - ratio) * 100);
                    if (save >= 5) EstRatioText = "预计节省约 " + save + "%";
                    else if (save <= -5) EstRatioText = "预计增大约 " + (-save) + "%";
                    else EstRatioText = "体积基本持平";
                }
                else { EstSizeText = "分析中…"; EstRatioText = ""; }

                if (EstimateSeconds > 0)
                    EstTimeText = IsVideo ? FormatTimeRange(EstimateSeconds) : (EstimateSeconds < 1 ? "不足 1 秒" : FormatTime(EstimateSeconds));
                else
                    EstTimeText = IsVideo ? "时长分析中…" : "";

                if (!IsRunning && !Done && (StatusText == "等待中" || StatusText.StartsWith("预计") || StatusText == "分析中…"))
                {
                    if (EstimatedBytes > 0)
                    {
                        int save = (int)Math.Round((1 - (double)EstimatedBytes / Math.Max(1, Size)) * 100);
                        if (save >= 5) SetStatus("预计 → " + FormatSize(EstimatedBytes) + "（-" + save + "%）", Pal.Green);
                        else SetStatus("预计收益较小，可调整参数", Pal.Orange);
                    }
                }
            }
            catch { }
        }

        public void SetStatus(string text, Brush brush)
        {
            StatusText = text;
            StatusBrush = brush ?? Pal.Text3;
        }

        // 后缀与真实格式一致性
        public void BuildMismatch(out string text, out int level)
        {
            text = ""; level = 0; // 0 无，1 提示，2 警告
            string extFam = FormatDetect.ExtFamily(Ext);
            string actualImg = (!IsVideo) ? MediaEngine.ImageFamily(this) : "";
            string actual = IsVideo
                ? (!string.IsNullOrEmpty(FormatName) ? FormatName : (SniffFamily != "UNKNOWN" ? SniffFamily : ""))
                : actualImg;

            bool extIsImg = FormatDetect.IsImageFamily(extFam);
            bool extIsVid = FormatDetect.IsVideoFamily(extFam);

            if (!string.IsNullOrEmpty(extFam) && !string.IsNullOrEmpty(SniffFamily) && SniffFamily != "UNKNOWN")
            {
                bool sniffImg = FormatDetect.IsImageFamily(SniffFamily);
                bool sniffVid = FormatDetect.IsVideoFamily(SniffFamily);
                if ((extIsImg && sniffVid) || (extIsVid && sniffImg))
                {
                    level = 2;
                    text = "扩展名 “" + Ext + "” 表示" + (extIsImg ? "图片" : "视频") +
                           "，但文件实际内容是" + (sniffImg ? "图片" : "视频") + "（" + SniffFamily + "）。将按真实内容处理。";
                    return;
                }
            }

            if (!IsVideo && extIsImg && !string.IsNullOrEmpty(actualImg) &&
                FormatDetect.IsImageFamily(actualImg) &&
                !string.Equals(extFam, actualImg, StringComparison.OrdinalIgnoreCase))
            {
                // JPEG 扩展名 jpg/jpeg 视为一致
                bool jpgAlias = (extFam == "JPEG" && actualImg == "JPEG");
                if (!jpgAlias)
                {
                    level = 1;
                    text = "扩展名是 " + Ext + "，但真实图片格式为 " + actualImg +
                           "（可能被直接改过后缀）。压缩输出将按所选编码生成正确后缀。";
                    return;
                }
            }

            if (IsVideo && extIsVid && !string.IsNullOrEmpty(FormatName))
            {
                string fn = FormatName.ToLowerInvariant();
                bool mp4Like = fn.Contains("mp4") || fn.Contains("mov") || fn.Contains("m4a") || fn.Contains("3gp");
                bool extMp4Like = extFam == "MP4" || extFam == "MOV" || extFam == "3GP";
                if ((extFam == "MKV" && !fn.Contains("matroska") && !fn.Contains("webm")) ||
                    (extFam == "WEBM" && !fn.Contains("webm") && !fn.Contains("matroska")) ||
                    ((extFam == "MP4" || extFam == "MOV") && !mp4Like && !fn.Contains("matroska")))
                {
                    level = 1;
                    text = "扩展名为 " + Ext + "，实际封装为 " + FormatName + "。输出将统一转为标准 MP4。";
                }
            }
        }

        public static string FormatSize(long bytes)
        {
            if (bytes <= 0) return "0 B";
            double b = bytes;
            string[] u = { "B", "KB", "MB", "GB" };
            int i = 0;
            while (b >= 1024 && i < u.Length - 1) { b /= 1024; i++; }
            return b.ToString(i == 0 ? "0" : "0.0", CultureInfo.InvariantCulture) + " " + u[i];
        }

        public static string FormatBitrate(long bps)
        {
            if (bps <= 0) return "";
            if (bps >= 1000000) return (bps / 1000000.0).ToString("0.0", CultureInfo.InvariantCulture) + " Mbps";
            return (bps / 1000.0).ToString("0", CultureInfo.InvariantCulture) + " kbps";
        }

        public static string FormatTime(double sec)
        {
            if (sec < 0) sec = 0;
            int s = (int)Math.Round(sec);
            int h = s / 3600, m = (s % 3600) / 60, ss = s % 60;
            if (h > 0) return h + ":" + m.ToString("00") + ":" + ss.ToString("00");
            return m + ":" + ss.ToString("00");
        }

        public static string FormatTimeRange(double sec)
        {
            double lo = sec * 0.7, hi = sec * 1.5;
            if (hi < 60) return "约 " + (int)Math.Round(lo) + "–" + (int)Math.Round(hi) + " 秒";
            return "约 " + FormatTime(lo) + " – " + FormatTime(hi);
        }
    }

    internal class InverseBoolToVis : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            bool b = value is bool && (bool)value;
            return b ? Visibility.Collapsed : Visibility.Visible;
        }
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        { throw new NotImplementedException(); }
    }

    internal class MainWindow : Window
    {
        private AppConfig _cfg;
        private MediaEngine _engine = new MediaEngine();
        private Task _engineReady;
        private string _baseTitle = "";
        private ImageSource _appIcon;
        private FileItem _item;
        private CancellationTokenSource _cts;
        private bool _running;

        private UIElement _emptyState;
        private UIElement _workArea;
        private Border _dropOverlay;

        private Image _preview;
        private TextBlock _fileName;
        private TextBlock _filePath;
        private StackPanel _infoPanel;
        private Border _mismatchBanner;
        private TextBlock _mismatchText;

        private FrameworkElement _settingsPanel;
        private UIElement _detailHint;
        private ContentControl _rightHost;

        private Border _resultBanner;
        private TextBlock _resultText;

        private TextBlock _sumOriginal, _sumEstimated, _sumBadgeText, _sumTime;
        private Border _sumBadge;
        private StackPanel _summaryPanel, _runPanel;
        private ProgressBar _overallProgress;
        private TextBlock _runCurrent;
        private TextBlock _runPercent;
        private TextBlock _runElapsed;
        private System.Windows.Threading.DispatcherTimer _runTimer;
        private System.Diagnostics.Stopwatch _runWatch;
        private double _runFraction;
        private bool _runIndeterminate;
        private TimeSpan _lastElapsed;
        private ComboBox _encoderCombo;
        private TextBlock _encoderHint;
        private Button _startBtn, _cancelBtn, _openDirBtn, _replaceBtn, _outputBtn;

        private static readonly string[] ImgFormats = { "智能推荐", "PNG 无损", "JPG 高质量", "WebP 高质量" };
        private static readonly string[] Edges = { "智能推荐", "原始尺寸", "长边 4096", "长边 2560", "长边 1920" };
        private const string EncAuto = "自动（优先 GPU，失败回退 CPU）";
        private const string EncX265 = "HEVC 软件 libx265（体积优先）";
        private const string EncNvenc = "HEVC NVENC（NVIDIA 显卡）";
        private const string EncQsv = "HEVC Quick Sync（Intel 核显）";
        private const string EncAmf = "HEVC AMF（AMD 显卡）";
        private const string EncMf = "HEVC Media Foundation GPU（Windows 通用硬件编码）";
        private const string EncX264 = "H.264 兼容 libx264（兼容性最好）";
        private static readonly string[] Presets = { "slow（慢、体积更小）", "medium（均衡，推荐）", "fast（快、体积略大）" };
        private static readonly string[] Heights = { "智能推荐", "原始分辨率", "2160p 上限", "1080p 上限", "720p 上限" };
        private static readonly string[] Audios = { "自动（AAC 直接复制，否则转 AAC）", "统一转 AAC 128k" };

        public MainWindow()
        {
            _cfg = AppConfig.Load();
            Title = "MyZip · 图片视频压缩（单文件版）";
            Width = 1040; Height = 760;
            MinWidth = 940; MinHeight = 680;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = Pal.Bg;
            FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI");
            FontSize = 13;
            AllowDrop = true;

            _appIcon = LoadEmbeddedImage("app.ico");
            if (_appIcon != null) Icon = _appIcon;

            BuildUi();
            _baseTitle = Title;
            TaskbarItemInfo = new System.Windows.Shell.TaskbarItemInfo
            {
                ProgressState = System.Windows.Shell.TaskbarItemProgressState.None,
                ProgressValue = 0
            };
            _engineReady = InitEngineAsync();

            DragEnter += OnDragEnter;
            DragOver += (s, e) => { if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effects = DragDropEffects.Copy; e.Handled = true; };
            DragLeave += (s, e) => _dropOverlay.Visibility = Visibility.Collapsed;
            Drop += OnDrop;
        }

        private Style S(string key) { return TryFindResource(key) as Style; }

        private static TextBlock T(string text, double size, Brush fg, FontWeight? weight = null)
        {
            var t = new TextBlock { Text = text, FontSize = size, Foreground = fg, TextWrapping = TextWrapping.Wrap };
            if (weight.HasValue) t.FontWeight = weight.Value;
            return t;
        }

        private Border Card(UIElement child, Thickness pad)
        {
            return new Border
            {
                Background = Pal.Card,
                CornerRadius = new CornerRadius(14),
                BorderBrush = Pal.Border,
                BorderThickness = new Thickness(1),
                Padding = pad,
                Child = child
            };
        }

        private void BuildUi()
        {
            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            BuildHeader(root);
            BuildContent(root);
            BuildBottom(root);

            _dropOverlay = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0xEE, 0xF2, 0xF7, 0xFF)),
                Visibility = Visibility.Collapsed,
                Child = new Border
                {
                    Margin = new Thickness(28),
                    CornerRadius = new CornerRadius(18),
                    BorderBrush = Pal.Accent,
                    BorderThickness = new Thickness(2),
                    Background = new SolidColorBrush(Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF)),
                    Child = new StackPanel
                    {
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                        Children = { MakeUploadIcon(72), T("松开鼠标，载入该文件", 18, Pal.Accent, FontWeights.SemiBold) }
                    }
                }
            };
            Grid.SetRowSpan(_dropOverlay, 3);
            root.Children.Add(_dropOverlay);

            Content = root;
        }

        private UIElement MakeUploadIcon(double size)
        {
            var grid = new Grid { Width = size, Height = size, Margin = new Thickness(0, 0, 0, 16) };
            grid.Children.Add(new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M36,46 L36,18 M24,30 L36,18 L48,30"),
                Stroke = Pal.Accent, StrokeThickness = 3.5,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
                Width = size, Height = size
            });
            grid.Children.Add(new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M16,44 V52 Q16,56 20,56 H52 Q56,56 56,52 V44"),
                Stroke = Pal.Accent, StrokeThickness = 3.5,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
                Width = size, Height = size
            });
            return grid;
        }

        private static ImageSource LoadEmbeddedImage(string suffix)
        {
            try
            {
                var asm = Assembly.GetExecutingAssembly();
                foreach (var name in asm.GetManifestResourceNames())
                {
                    if (!name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) continue;
                    using (var stream = asm.GetManifestResourceStream(name))
                    {
                        if (stream == null) continue;
                        var bmp = new BitmapImage();
                        bmp.BeginInit();
                        bmp.CacheOption = BitmapCacheOption.OnLoad;
                        bmp.StreamSource = stream;
                        bmp.EndInit();
                        bmp.Freeze();
                        return bmp;
                    }
                }
            }
            catch { }
            return null;
        }

        private void BuildHeader(Grid root)
        {
            var header = new Border
            {
                Background = Pal.Card, BorderBrush = Pal.Border, BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(22, 12, 22, 12)
            };
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            UIElement logo;
            if (_appIcon != null)
            {
                var iconImage = new Image
                {
                    Source = _appIcon,
                    Width = 38,
                    Height = 38,
                    Margin = new Thickness(0, 0, 12, 0)
                };
                RenderOptions.SetBitmapScalingMode(iconImage, BitmapScalingMode.HighQuality);
                logo = iconImage;
            }
            else
            {
                var fallback = new Border
                {
                    Width = 38, Height = 38, CornerRadius = new CornerRadius(11),
                    Background = new LinearGradientBrush(Color.FromRgb(0x4D, 0x6B, 0xFE), Color.FromRgb(0x8A, 0xA0, 0xFF), 45),
                    Child = T("Z", 18, Brushes.White, FontWeights.Bold),
                    Margin = new Thickness(0, 0, 12, 0)
                };
                ((TextBlock)fallback.Child).HorizontalAlignment = HorizontalAlignment.Center;
                ((TextBlock)fallback.Child).VerticalAlignment = VerticalAlignment.Center;
                logo = fallback;
            }
            Grid.SetColumn(logo, 0); g.Children.Add(logo);

            var titleBox = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            titleBox.Children.Add(T("MyZip", 15, Pal.Text1, FontWeights.Bold));
            titleBox.Children.Add(T("单文件 · 图片 / 视频本地压缩 · 优先画质与 HEVC", 11.5, Pal.Text3));
            Grid.SetColumn(titleBox, 1); g.Children.Add(titleBox);

            var ffPill = new Border
            {
                CornerRadius = new CornerRadius(15), Padding = new Thickness(12, 6, 12, 6),
                Background = Pal.AccentSoft, Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center,
                Child = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Children =
                    {
                        new System.Windows.Shapes.Ellipse { Width=7, Height=7, Fill=Pal.Accent, Margin=new Thickness(0,0,7,0), VerticalAlignment=VerticalAlignment.Center },
                        (_ffText = T("正在检测 ffmpeg…", 12, Pal.Accent))
                    }
                }
            };
            ffPill.MouseLeftButtonUp += (s, e) => ChooseFfmpeg();
            Grid.SetColumn(ffPill, 2); g.Children.Add(ffPill);
            header.Child = g;
            Grid.SetRow(header, 0); root.Children.Add(header);
        }

        private TextBlock _ffText;

        private void BuildContent(Grid root)
        {
            var content = new Grid { Margin = new Thickness(18, 16, 18, 14) };
            _emptyState = BuildEmptyState();
            content.Children.Add(_emptyState);

            _workArea = BuildWorkArea();
            _workArea.Visibility = Visibility.Collapsed;
            content.Children.Add(_workArea);

            Grid.SetRow(content, 1);
            root.Children.Add(content);
        }

        private UIElement BuildEmptyState()
        {
            var dash = new System.Windows.Shapes.Rectangle
            {
                RadiusX = 18, RadiusY = 18, Stroke = Pal.AccentBorder, StrokeThickness = 2,
                StrokeDashArray = new DoubleCollection { 7, 5 },
                Fill = new SolidColorBrush(Color.FromRgb(0xFB, 0xFC, 0xFF))
            };
            var btn = new Button { Content = "选择图片 / 视频", Style = S("PrimaryBtn"), Margin = new Thickness(0, 18, 0, 0) };
            btn.Click += (s, e) => BrowseFiles();
            var sp = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    MakeUploadIcon(84),
                    T("将单个文件拖拽到此处", 20, Pal.Text1, FontWeights.SemiBold),
                    T("支持 JPG / PNG / WebP / BMP / TIFF / MP4 / MOV / MKV / WebM 等；自动识别后缀与真实格式不一致", 12.5, Pal.Text3),
                    btn
                }
            };
            var grid = new Grid();
            grid.Children.Add(dash);
            grid.Children.Add(sp);
            grid.MouseLeftButtonUp += (s, e) => BrowseFiles();
            grid.Cursor = Cursors.Hand;
            return grid;
        }

        private UIElement BuildWorkArea()
        {
            var cols = new Grid();
            cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(390) });
            cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // 左：预览 + 详细信息
            var leftScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 0, 14, 0) };
            var leftStack = new StackPanel();

            var previewCard = Card(null, new Thickness(14));
            var previewGrid = new Grid { Height = 210 };
            var ph = new Border
            {
                CornerRadius = new CornerRadius(11), Background = Pal.AccentSoft,
                Child = T("预览生成中…", 13, Pal.Accent)
            };
            ((TextBlock)ph.Child).HorizontalAlignment = HorizontalAlignment.Center;
            ((TextBlock)ph.Child).VerticalAlignment = VerticalAlignment.Center;
            _preview = new Image { Stretch = Stretch.Uniform, Visibility = Visibility.Collapsed };
            RenderOptions.SetBitmapScalingMode(_preview, BitmapScalingMode.HighQuality);
            previewGrid.Children.Add(ph);
            previewGrid.Children.Add(_preview);
            previewCard.Child = previewGrid;
            leftStack.Children.Add(previewCard);

            var nameCard = Card(null, new Thickness(16));
            var nameStack = new StackPanel();
            _fileName = T("", 15, Pal.Text1, FontWeights.Bold);
            _fileName.TextTrimming = TextTrimming.CharacterEllipsis;
            nameStack.Children.Add(_fileName);
            _filePath = T("", 11.5, Pal.Text3);
            _filePath.TextTrimming = TextTrimming.CharacterEllipsis;
            _filePath.Margin = new Thickness(0, 5, 0, 0);
            _filePath.ToolTip = "";
            nameStack.Children.Add(_filePath);

            _mismatchBanner = new Border
            {
                Background = Pal.OrangeSoft, BorderBrush = Pal.OrangeBorder, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10), Padding = new Thickness(11, 9, 11, 9),
                Margin = new Thickness(0, 12, 0, 0), Visibility = Visibility.Collapsed
            };
            _mismatchText = T("", 12, Pal.Orange);
            _mismatchBanner.Child = _mismatchText;
            nameStack.Children.Add(_mismatchBanner);

            _replaceBtn = new Button { Content = "更换文件", Style = S("SecondaryBtn"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 12, 0, 0) };
            _replaceBtn.Click += (s, e) => BrowseFiles();
            nameStack.Children.Add(_replaceBtn);
            nameCard.Child = nameStack;
            nameCard.Margin = new Thickness(0, 12, 0, 0);
            leftStack.Children.Add(nameCard);

            var infoCard = Card(null, new Thickness(16));
            var infoStack = new StackPanel();
            infoStack.Children.Add(T("文件信息", 13.5, Pal.Text1, FontWeights.SemiBold));
            _infoPanel = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            _infoPanel.Children.Add(T("正在读取详细信息…", 12, Pal.Text3));
            infoStack.Children.Add(_infoPanel);
            infoCard.Child = infoStack;
            infoCard.Margin = new Thickness(0, 12, 0, 0);
            leftStack.Children.Add(infoCard);

            leftScroll.Content = leftStack;
            Grid.SetColumn(leftScroll, 0);
            cols.Children.Add(leftScroll);

            // 右：方案
            _rightHost = new ContentControl();
            _detailHint = BuildDetailHint();
            _settingsPanel = BuildSettingsPanel();
            _rightHost.Content = _detailHint;
            Grid.SetColumn(_rightHost, 1);
            cols.Children.Add(_rightHost);

            return cols;
        }

        private UIElement BuildDetailHint()
        {
            var card = Card(null, new Thickness(24));
            var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(T("未载入文件", 15, Pal.Text2, FontWeights.SemiBold));
            sp.Children.Add(T("拖入或选择一个图片 / 视频后，可在此调整压缩方案。", 12.5, Pal.Text3));
            card.Child = sp;
            return card;
        }

        private FrameworkElement BuildSettingsPanel()
        {
            var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            var stack = new StackPanel();

            stack.Children.Add(T("压缩方案", 16, Pal.Text1, FontWeights.Bold));

            _resultBanner = new Border
            {
                CornerRadius = new CornerRadius(11), Padding = new Thickness(13, 11, 13, 11),
                Margin = new Thickness(0, 12, 0, 0), Visibility = Visibility.Collapsed,
                Background = Pal.GreenSoft
            };
            var rg = new Grid();
            rg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            rg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _resultText = T("", 12.5, Pal.Green);
            Grid.SetColumn(_resultText, 0); rg.Children.Add(_resultText);
            _openDirBtn = new Button { Content = "打开目录", Style = S("GhostBtn"), Visibility = Visibility.Collapsed };
            _openDirBtn.Click += (s, e) => OpenOutputDir();
            Grid.SetColumn(_openDirBtn, 1); rg.Children.Add(_openDirBtn);
            _resultBanner.Child = rg;
            stack.Children.Add(_resultBanner);

            var banner = new Border
            {
                Background = Pal.AccentSoft, BorderBrush = Pal.AccentBorder, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(11), Padding = new Thickness(13, 11, 13, 11),
                Margin = new Thickness(0, 14, 0, 16)
            };
            var recText = T("", 12.5, Pal.Text2);
            recText.SetBinding(TextBlock.TextProperty, new Binding("Recommendation"));
            banner.Child = recText;
            stack.Children.Add(banner);

            var imgGroup = new StackPanel();
            imgGroup.Children.Add(Field("输出格式", MakeCombo(ImgFormats, "ImgFormat")));
            var qLabel = MakeBoundLabel("QualityText");
            imgGroup.Children.Add(FieldWithValue("画质", qLabel, MakeSlider("Quality", 75, 100), "数值越高越清晰，体积越大"));
            imgGroup.Children.Add(Field("分辨率（长边上限）", MakeCombo(Edges, "MaxEdge"), "仅在超过上限时缩小，不会放大"));
            stack.Children.Add(imgGroup);

            var vidGroup = new StackPanel();
            _encoderCombo = MakeCombo(EncoderChoices(), "VideoEncoder");
            vidGroup.Children.Add(Field("视频编码", _encoderCombo));
            _encoderHint = T(MediaEngine.HwNote, 11, Pal.Text3);
            _encoderHint.Margin = new Thickness(0, -6, 0, 14);
            _encoderHint.TextWrapping = TextWrapping.Wrap;
            vidGroup.Children.Add(_encoderHint);
            vidGroup.Children.Add(FieldWithValue("画质（CRF）", MakeBoundLabel("CrfText"), MakeSlider("Crf", 18, 32), "数值越低画质越好、体积越大；默认 26 均衡；硬件编码下该值对应 CQ/全局质量"));
            vidGroup.Children.Add(Field("编码速度预设", MakeCombo(Presets, "Preset"), "CPU 编码：fast 更快但体积略大，slow 更慢但压缩率更高；GPU 编码预设影响较小"));
            vidGroup.Children.Add(Field("分辨率上限", MakeCombo(Heights, "MaxHeight"), "智能模式下超过 1080p 的视频降至 1080p"));
            vidGroup.Children.Add(Field("音频", MakeCombo(Audios, "AudioMode")));
            stack.Children.Add(vidGroup);

            var inv = new InverseBoolToVis();
            imgGroup.SetBinding(UIElement.VisibilityProperty, new Binding("IsVideo") { Converter = inv });
            vidGroup.SetBinding(UIElement.VisibilityProperty, new Binding("IsVideo") { Converter = new BooleanToVisibilityConverter() });

            var estCard = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0xF7, 0xF9, 0xFF)),
                CornerRadius = new CornerRadius(12), Padding = new Thickness(15, 13, 15, 13),
                Margin = new Thickness(0, 2, 0, 14)
            };
            var eg = new StackPanel();
            eg.Children.Add(EstRow("预计输出大小", "EstSizeText", true));
            eg.Children.Add(EstRow("压缩比例", "EstRatioText", false));
            eg.Children.Add(EstRow("预计耗时", "EstTimeText", false));
            estCard.Child = eg;
            stack.Children.Add(estCard);

            var skipCheck = new CheckBox
            {
                Style = S("OptCheck"),
                Content = "压缩后没有明显变小（<2%）时自动跳过并删除输出",
                IsChecked = _cfg.SkipIfLarger, Margin = new Thickness(0, 0, 0, 10)
            };
            skipCheck.Checked += (s, e) => { _cfg.SkipIfLarger = true; _cfg.Save(); };
            skipCheck.Unchecked += (s, e) => { _cfg.SkipIfLarger = false; _cfg.Save(); };
            stack.Children.Add(skipCheck);

            stack.Children.Add(T("默认输出到源文件同目录，文件名追加 _compressed，不会覆盖原文件。", 11.5, Pal.Text3));

            var card = Card(stack, new Thickness(22));
            scroll.Content = card;
            return scroll;
        }

        private UIElement EstRow(string label, string path, bool strong)
        {
            var g = new Grid { Margin = new Thickness(0, 4, 0, 4) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var lab = T(label, 12.5, Pal.Text2);
            Grid.SetColumn(lab, 0);
            g.Children.Add(lab);
            var v = T("", strong ? 15 : 12.5, strong ? Pal.Accent : Pal.Text1, strong ? FontWeights.Bold : FontWeights.Normal);
            v.SetBinding(TextBlock.TextProperty, new Binding(path));
            Grid.SetColumn(v, 1);
            g.Children.Add(v);
            return g;
        }

        private UIElement Field(string label, UIElement input, string hint = null)
        {
            var sp = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
            sp.Children.Add(T(label, 12, Pal.Text2, FontWeights.Medium));
            sp.Children.Add(new Border { Margin = new Thickness(0, 7, 0, 0), Child = input });
            if (!string.IsNullOrEmpty(hint))
            {
                var h = T(hint, 11, Pal.Text3);
                h.Margin = new Thickness(0, 6, 0, 0);
                sp.Children.Add(h);
            }
            return sp;
        }

        private UIElement FieldWithValue(string label, UIElement value, UIElement input, string hint)
        {
            var sp = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(T(label, 12, Pal.Text2, FontWeights.Medium), 0);
            g.Children.Add(T(label, 12, Pal.Text2, FontWeights.Medium));
            Grid.SetColumn(value, 1);
            g.Children.Add(value);
            sp.Children.Add(g);
            sp.Children.Add(new Border { Margin = new Thickness(0, 8, 0, 0), Child = input });
            var h = T(hint, 11, Pal.Text3);
            h.Margin = new Thickness(0, 6, 0, 0);
            sp.Children.Add(h);
            return sp;
        }

        private ComboBox MakeCombo(IEnumerable<string> items, string bindPath)
        {
            var cb = new ComboBox { Style = S("OptCombo"), ItemsSource = items.ToList() };
            cb.SetBinding(Selector.SelectedItemProperty, new Binding(bindPath) { Mode = BindingMode.TwoWay });
            return cb;
        }

        private List<string> EncoderChoices()
        {
            var list = new List<string> { EncAuto, EncX265 };
            var eng = _engine;
            if (eng != null)
            {
                if (eng.HasNvenc) list.Add(EncNvenc);
                if (eng.HasQsv) list.Add(EncQsv);
                if (eng.HasAmf) list.Add(EncAmf);
                if (eng.HasMfHevc) list.Add(EncMf);
            }
            else if (!string.IsNullOrEmpty(MediaEngine.WorkingHevcHw))
            {
                if (MediaEngine.WorkingHevcHw == "nvenc") list.Add(EncNvenc);
                else if (MediaEngine.WorkingHevcHw == "qsv") list.Add(EncQsv);
                else if (MediaEngine.WorkingHevcHw == "amf") list.Add(EncAmf);
                else if (MediaEngine.WorkingHevcHw == "mf") list.Add(EncMf);
            }
            list.Add(EncX264);
            return list;
        }

        private void RefreshEncoderUi()
        {
            if (_encoderCombo != null)
            {
                string current = _item != null ? _item.VideoEncoder : EncAuto;
                _encoderCombo.ItemsSource = EncoderChoices();
                if (_item != null && !EncoderChoices().Contains(current))
                    _item.VideoEncoder = EncAuto;
            }
            if (_encoderHint != null)
            {
                _encoderHint.Text = MediaEngine.HwNote;
                bool hw = !string.IsNullOrEmpty(MediaEngine.WorkingHevcHw);
                _encoderHint.Foreground = hw ? Pal.Green : Pal.Orange;
            }
        }

        private Slider MakeSlider(string bindPath, int min, int max)
        {
            var sl = new Slider
            {
                Style = S("OptSlider"), Minimum = min, Maximum = max,
                TickFrequency = 1, IsSnapToTickEnabled = true
            };
            sl.SetBinding(RangeBase.ValueProperty, new Binding(bindPath) { Mode = BindingMode.TwoWay });
            return sl;
        }

        private TextBlock MakeBoundLabel(string path)
        {
            var t = T("", 11.5, Pal.Accent, FontWeights.Medium);
            t.SetBinding(TextBlock.TextProperty, new Binding(path));
            return t;
        }

        private void BuildBottom(Grid root)
        {
            var bar = new Border
            {
                Background = Pal.Card, BorderBrush = Pal.Border, BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(20, 12, 20, 12)
            };
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _outputBtn = new Button { Style = S("GhostBtn"), HorizontalAlignment = HorizontalAlignment.Left, MaxWidth = 250, Content = "输出位置：与源文件相同" };
            _outputBtn.Click += (s, e) => ChooseOutputDir();
            Grid.SetColumn(_outputBtn, 0); g.Children.Add(_outputBtn);

            _summaryPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(18, 0, 0, 0) };
            _summaryPanel.Children.Add(MiniStat("原始大小", out _sumOriginal));
            var arrow = T("→", 15, Pal.Text3, FontWeights.Medium);
            arrow.VerticalAlignment = VerticalAlignment.Bottom; arrow.Margin = new Thickness(12, 0, 12, 6);
            _summaryPanel.Children.Add(arrow);
            _summaryPanel.Children.Add(MiniStat("预计输出", out _sumEstimated));
            _sumBadge = new Border
            {
                Background = Pal.GreenSoft, CornerRadius = new CornerRadius(8), Padding = new Thickness(9, 4, 9, 4),
                Margin = new Thickness(14, 14, 0, 0), VerticalAlignment = VerticalAlignment.Center,
                Child = (_sumBadgeText = T("预计节省 0%", 12, Pal.Green, FontWeights.SemiBold))
            };
            _summaryPanel.Children.Add(_sumBadge);
            _sumTime = T("", 11.5, Pal.Text3);
            _sumTime.VerticalAlignment = VerticalAlignment.Center;
            _sumTime.Margin = new Thickness(14, 2, 0, 0);
            _summaryPanel.Children.Add(_sumTime);
            Grid.SetColumn(_summaryPanel, 1); g.Children.Add(_summaryPanel);

            _runPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(18, 0, 0, 0), Visibility = Visibility.Collapsed };
            _overallProgress = new ProgressBar { Style = S("SlimProgress"), Width = 210, Height = 8, Minimum = 0, Maximum = 100, VerticalAlignment = VerticalAlignment.Center };
            _runPanel.Children.Add(_overallProgress);
            _runPercent = T("0%", 12, Pal.Accent, FontWeights.SemiBold);
            _runPercent.VerticalAlignment = VerticalAlignment.Center;
            _runPercent.Margin = new Thickness(10, 0, 0, 0);
            _runPanel.Children.Add(_runPercent);
            _runElapsed = T("已用 0 秒", 12, Pal.Text2);
            _runElapsed.VerticalAlignment = VerticalAlignment.Center;
            _runElapsed.Margin = new Thickness(12, 0, 0, 0);
            _runPanel.Children.Add(_runElapsed);
            _runCurrent = T("", 12, Pal.Text3);
            _runCurrent.VerticalAlignment = VerticalAlignment.Center;
            _runCurrent.Margin = new Thickness(12, 0, 0, 0);
            _runCurrent.MaxWidth = 220;
            _runCurrent.TextTrimming = TextTrimming.CharacterEllipsis;
            _runPanel.Children.Add(_runCurrent);
            Grid.SetColumn(_runPanel, 1); g.Children.Add(_runPanel);

            var btnRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _cancelBtn = new Button { Content = "取消", Style = S("SecondaryBtn"), Margin = new Thickness(0, 0, 10, 0), Visibility = Visibility.Collapsed };
            _cancelBtn.Click += (s, e) => { if (_cts != null) _cts.Cancel(); };
            btnRow.Children.Add(_cancelBtn);
            _startBtn = new Button { Content = "开始压缩", Style = S("PrimaryBtn"), Width = 132, Height = 40, IsEnabled = false };
            _startBtn.Click += async (s, e) => await RunCompressAsync();
            btnRow.Children.Add(_startBtn);
            Grid.SetColumn(btnRow, 2); g.Children.Add(btnRow);

            bar.Child = g;
            Grid.SetRow(bar, 2);
            root.Children.Add(bar);
            UpdateOutputButton();
        }

        private UIElement MiniStat(string label, out TextBlock value)
        {
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(T(label, 11, Pal.Text3));
            value = T("—", 15, Pal.Text1, FontWeights.Bold);
            value.Margin = new Thickness(0, 2, 0, 0);
            sp.Children.Add(value);
            return sp;
        }

        private async Task InitEngineAsync()
        {
            await Task.Run(() =>
            {
                _engine.Ffmpeg = MediaEngine.FindFfmpeg(_cfg.FfmpegPath);
                if (_engine.Ffmpeg != null) _engine.DetectEncoders();
            });
            RefreshEncoderUi();

            if (_engine.Ffmpeg != null)
            {
                _cfg.FfmpegPath = _engine.Ffmpeg;
                _cfg.Save();
                string ver = "ffmpeg 已就绪";
                try
                {
                    var info = MediaEngine.RunCapture(_engine.Ffmpeg, "-hide_banner -version", 5000);
                    var first = (info ?? "").Split('\n').FirstOrDefault();
                    if (!string.IsNullOrEmpty(first) && first.Length < 60) ver = first.Trim();
                }
                catch { }
                _ffText.Text = ver;
                SetPillColor(Pal.GreenSoft, Pal.Green);
                _ffText.ToolTip = _engine.Ffmpeg + "\n点击可重新选择 ffmpeg.exe";
            }
            else
            {
                _ffText.Text = "未找到 ffmpeg，点击指定";
                SetPillColor(Pal.RedSoft, Pal.Red);
            }
        }

        private void SetPillColor(Brush bg, Brush fg)
        {
            var panel = _ffText.Parent as StackPanel;
            if (panel != null && panel.Parent is Border) ((Border)panel.Parent).Background = bg;
            _ffText.Foreground = fg;
            if (panel != null)
            {
                foreach (var c in panel.Children)
                    if (c is System.Windows.Shapes.Ellipse) ((System.Windows.Shapes.Ellipse)c).Fill = fg;
            }
        }

        private void ChooseFfmpeg()
        {
            var dlg = new OpenFileDialog { Title = "选择 ffmpeg.exe", Filter = "ffmpeg.exe|ffmpeg.exe|可执行文件|*.exe|所有文件|*.*" };
            if (dlg.ShowDialog(this) == true)
            {
                var n = MediaEngine.NormalizeExe(dlg.FileName, "ffmpeg.exe");
                if (n == null) { MessageBox.Show(this, "该位置未找到有效的 ffmpeg.exe。", "提示"); return; }
                _cfg.FfmpegPath = n; _cfg.Save();
                var ignored = InitEngineAsync();
            }
        }

        private void ChooseOutputDir()
        {
            var dlg = new System.Windows.Forms.FolderBrowserDialog { Description = "选择压缩文件的输出目录", ShowNewFolderButton = true };
            if (_cfg.OutputMode == "custom" && Directory.Exists(_cfg.OutputDir)) dlg.SelectedPath = _cfg.OutputDir;
            if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            {
                _cfg.OutputMode = "custom"; _cfg.OutputDir = dlg.SelectedPath; _cfg.Save(); UpdateOutputButton();
            }
        }

        private void UpdateOutputButton()
        {
            if (_cfg.OutputMode == "custom" && !string.IsNullOrEmpty(_cfg.OutputDir))
            {
                _outputBtn.Content = "输出位置：" + _cfg.OutputDir;
                _outputBtn.ToolTip = _cfg.OutputDir + "\n点击更改";
            }
            else
            {
                _outputBtn.Content = "输出位置：与源文件相同（点击更改）";
                _outputBtn.ToolTip = "点击选择自定义输出目录";
            }
        }

        // ---------- 拖放 / 选择（单文件） ----------
        private void OnDragEnter(object sender, DragEventArgs e)
        {
            if (_running) { e.Effects = DragDropEffects.None; return; }
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                e.Effects = DragDropEffects.Copy;
                _dropOverlay.Visibility = Visibility.Visible;
            }
            e.Handled = true;
        }

        private void OnDrop(object sender, DragEventArgs e)
        {
            _dropOverlay.Visibility = Visibility.Collapsed;
            if (_running) return;
            var paths = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (paths == null || paths.Length == 0) return;
            string file = paths.FirstOrDefault(p => File.Exists(p) && IsSupported(p));
            if (file == null)
            {
                foreach (var p in paths)
                {
                    if (Directory.Exists(p))
                    {
                        try
                        {
                            file = Directory.EnumerateFiles(p, "*", SearchOption.AllDirectories).FirstOrDefault(IsSupported);
                        }
                        catch { }
                        if (file != null) break;
                    }
                }
            }
            if (file != null) LoadFile(file);
            else MessageBox.Show(this, "未发现支持的图片或视频文件。", "提示");
        }

        private void BrowseFiles()
        {
            if (_running) return;
            var dlg = new OpenFileDialog
            {
                Title = "选择一个图片或视频",
                Multiselect = false,
                Filter = "图片和视频|*.jpg;*.jpeg;*.png;*.webp;*.bmp;*.gif;*.tif;*.tiff;*.mp4;*.mov;*.mkv;*.avi;*.webm;*.m4v;*.flv;*.ts;*.wmv;*.mpg;*.mpeg;*.3gp|所有文件|*.*"
            };
            if (dlg.ShowDialog(this) == true) LoadFile(dlg.FileName);
        }

        private static bool IsSupported(string path)
        {
            var ext = Path.GetExtension(path);
            return MediaEngine.IsImageExt(ext) || MediaEngine.IsVideoExt(ext);
        }

        internal void LoadInitialPaths(IEnumerable<string> paths)
        {
            var f = paths.Where(p => File.Exists(p)).FirstOrDefault(IsSupported);
            if (f != null) LoadFile(f);
        }

        private void LoadFile(string path)
        {
            try
            {
                var fi = new FileInfo(path);
                var ext = fi.Extension.ToLowerInvariant();
                var item = new FileItem
                {
                    Path = path,
                    Name = fi.Name,
                    Size = fi.Length,
                    Modified = fi.LastWriteTime,
                    Ext = ext,
                    IsVideo = MediaEngine.IsVideoExt(ext)
                };
                item.SniffFamily = FormatDetect.Sniff(path);
                // 以文件头魔数为准纠正图片/视频大类（覆盖“视频改 .jpg”等情况）；
                // 魔数无法识别时回退到扩展名。
                if (FormatDetect.IsVideoFamily(item.SniffFamily)) item.IsVideo = true;
                else if (FormatDetect.IsImageFamily(item.SniffFamily)) item.IsVideo = false;

                _item = item;
                _emptyState.Visibility = Visibility.Collapsed;
                _workArea.Visibility = Visibility.Visible;
                _rightHost.Content = _settingsPanel;
                _settingsPanel.DataContext = item;
                _startBtn.IsEnabled = true;
                _resultBanner.Visibility = Visibility.Collapsed;
                _openDirBtn.Visibility = Visibility.Collapsed;
                _preview.Source = null;
                _preview.Visibility = Visibility.Collapsed;

                _fileName.Text = item.Name;
                _filePath.Text = path;
                _filePath.ToolTip = path;
                BuildBasicInfo(item);
                BuildMismatch(item);
                item.Recalc();
                UpdateSummary();

                var ignored = ProbeAsync(item);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "载入文件失败：" + ex.Message, "提示");
            }
        }

        private async Task ProbeAsync(FileItem item)
        {
            if (_engineReady != null) { try { await _engineReady; } catch { } }
            await Task.Run(() =>
            {
                _engine.Probe(item);
                _engine.MakeThumb(item);
            });
            await Dispatcher.InvokeAsync(() =>
            {
                if (!ReferenceEquals(_item, item)) return;
                if (item.Thumb != null)
                {
                    _preview.Source = item.Thumb;
                    _preview.Visibility = Visibility.Visible;
                }
                item.Recalc();
                BuildDetailedInfo(item);
                BuildMismatch(item);
                UpdateSummary();
            });
        }

        private void BuildMismatch(FileItem item)
        {
            string text; int level;
            item.BuildMismatch(out text, out level);
            if (string.IsNullOrEmpty(text))
            {
                _mismatchBanner.Visibility = Visibility.Collapsed;
                return;
            }
            _mismatchBanner.Visibility = Visibility.Visible;
            _mismatchText.Text = "⚠ " + text;
            if (level >= 2)
            {
                _mismatchBanner.Background = Pal.RedSoft;
                _mismatchBanner.BorderBrush = Pal.Red;
                _mismatchText.Foreground = Pal.Red;
            }
            else
            {
                _mismatchBanner.Background = Pal.OrangeSoft;
                _mismatchBanner.BorderBrush = Pal.OrangeBorder;
                _mismatchText.Foreground = Pal.Orange;
            }
        }

        private void ClearInfo()
        {
            _infoPanel.Children.Clear();
        }

        private void AddInfoRow(string label, string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return;
            var g = new Grid { Margin = new Thickness(0, 4, 0, 4) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(92) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var l = T(label, 12, Pal.Text3);
            Grid.SetColumn(l, 0); g.Children.Add(l);
            var v = T(value, 12, Pal.Text1);
            Grid.SetColumn(v, 1); g.Children.Add(v);
            _infoPanel.Children.Add(g);
        }

        private void BuildBasicInfo(FileItem it)
        {
            ClearInfo();
            AddInfoRow("文件大小", FileItem.FormatSize(it.Size));
            AddInfoRow("扩展名", string.IsNullOrEmpty(it.Ext) ? "（无）" : it.Ext);
            AddInfoRow("修改时间", it.Modified.ToString("yyyy-MM-dd HH:mm:ss"));
            AddInfoRow("完整路径", it.Path);
            AddInfoRow("媒体探测", "正在读取编码与分辨率…");
        }

        private void BuildDetailedInfo(FileItem it)
        {
            ClearInfo();

            string actual;
            if (it.IsVideo)
                actual = FormatDetect.VideoCodecLabel(it.Codec);
            else
                actual = FormatDetect.ImageCodecLabel(it.Codec);
            if (string.IsNullOrEmpty(actual)) actual = it.SniffFamily != "UNKNOWN" ? it.SniffFamily : "未知";
            if (!string.IsNullOrEmpty(it.SniffFamily) && it.SniffFamily != "UNKNOWN")
                actual += "（文件头：" + it.SniffFamily + "）";

            AddInfoRow("真实格式", actual);
            AddInfoRow("扩展名", string.IsNullOrEmpty(it.Ext) ? "（无）" : it.Ext);
            if (it.IsVideo && !string.IsNullOrEmpty(it.FormatName))
                AddInfoRow("封装容器", it.FormatName);
            AddInfoRow("文件大小", FileItem.FormatSize(it.Size));
            AddInfoRow("修改时间", it.Modified.ToString("yyyy-MM-dd HH:mm:ss"));

            if (it.Width > 0 && it.Height > 0)
                AddInfoRow("分辨率", it.Width + " × " + it.Height);

            if (it.IsVideo)
            {
                if (it.Duration > 0) AddInfoRow("时长", FileItem.FormatTime(it.Duration));
                if (it.Fps > 0) AddInfoRow("帧率", Math.Round(it.Fps, 2).ToString("0.##") + " fps");
                if (!string.IsNullOrEmpty(it.Codec)) AddInfoRow("视频编码", FormatDetect.VideoCodecLabel(it.Codec));
                if (!string.IsNullOrEmpty(it.PixFmt)) AddInfoRow("像素格式", it.PixFmt);
                if (it.Bitrate > 0) AddInfoRow("视频码率", FileItem.FormatBitrate(it.Bitrate));
                if (it.HasAudio)
                {
                    var sb = new StringBuilder();
                    sb.Append(FormatDetect.VideoCodecLabel(it.AudioCodec).Replace("H.264/AVC", it.AudioCodec.ToUpperInvariant()));
                    if (it.AudioSampleRate > 0) sb.Append(" · " + (it.AudioSampleRate / 1000.0).ToString("0.0") + " kHz");
                    if (it.AudioChannels > 0) sb.Append(" · " + (it.AudioChannels == 1 ? "单声道" : it.AudioChannels == 2 ? "立体声" : it.AudioChannels + " 声道"));
                    if (it.AudioBitrate > 0) sb.Append(" · " + FileItem.FormatBitrate(it.AudioBitrate));
                    AddInfoRow("音频", sb.ToString());
                }
                else AddInfoRow("音频", "无音轨");
            }
            else
            {
                if (!string.IsNullOrEmpty(it.PixFmt)) AddInfoRow("像素格式", it.PixFmt);
            }

            AddInfoRow("完整路径", it.Path);
        }

        private void UpdateSummary()
        {
            if (_item == null)
            {
                _sumOriginal.Text = "—"; _sumEstimated.Text = "—"; _sumTime.Text = "";
                _sumBadge.Visibility = Visibility.Collapsed;
                return;
            }
            var it = _item;
            _sumOriginal.Text = FileItem.FormatSize(it.Size);
            _sumEstimated.Text = it.EstimatedBytes > 0 ? FileItem.FormatSize(it.EstimatedBytes) : "分析中";
            int save = it.EstimatedBytes > 0
                ? (int)Math.Round((1 - (double)it.EstimatedBytes / Math.Max(1, it.Size)) * 100) : 0;
            string prefix = it.Done && it.OutputSize > 0 ? "实际减小 " : "预计节省 ";
            if (save >= 5)
            {
                _sumBadge.Visibility = Visibility.Visible;
                _sumBadgeText.Text = prefix + save + "%";
                _sumBadge.Background = Pal.GreenSoft; _sumBadgeText.Foreground = Pal.Green;
            }
            else if (save <= -5 && !(it.Done && it.OutputSize > 0))
            {
                _sumBadge.Visibility = Visibility.Visible;
                _sumBadgeText.Text = "预计增大 " + (-save) + "%";
                _sumBadge.Background = Pal.RedSoft; _sumBadgeText.Foreground = Pal.Red;
            }
            else _sumBadge.Visibility = Visibility.Collapsed;

            if (it.Done && it.OutputSize > 0)
                _sumTime.Text = string.IsNullOrEmpty(it.EstTimeText) ? "已完成" : it.EstTimeText;
            else
                _sumTime.Text = it.EstimateSeconds > 0
                    ? ("预计耗时 " + (it.IsVideo ? FileItem.FormatTimeRange(it.EstimateSeconds) :
                        (it.EstimateSeconds < 1 ? "不足 1 秒" : FileItem.FormatTime(it.EstimateSeconds))))
                    : "";
        }

        // ---------- 执行 ----------
        private async Task RunCompressAsync()
        {
            if (_running || _item == null) return;
            if (_engine.Ffmpeg == null)
            {
                MessageBox.Show(this, "未找到 ffmpeg，请先点击右上角指定 ffmpeg.exe。", "无法开始");
                ChooseFfmpeg();
                return;
            }
            if (_engineReady != null) { try { await _engineReady; } catch { } }
            var it = _item;
            string startBackend = MediaEngine.ResolveBackend(it);
            if (it.IsVideo && startBackend == "x265" && !_engine.HasX265)
            {
                if (MessageBox.Show(this, "当前 ffmpeg 缺少 libx265，HEVC 软件编码可能失败。仍要继续吗？",
                        "编码器提示", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                    return;
            }

            _running = true;
            _cts = new CancellationTokenSource();
            _startBtn.Visibility = Visibility.Collapsed;
            _cancelBtn.Visibility = Visibility.Visible;
            _summaryPanel.Visibility = Visibility.Collapsed;
            _runPanel.Visibility = Visibility.Visible;
            _overallProgress.Value = 0;
            _runFraction = 0;
            _runIndeterminate = !(it.IsVideo && it.Duration > 0);
            _overallProgress.IsIndeterminate = _runIndeterminate;
            _runPercent.Text = _runIndeterminate ? "处理中" : "0%";
            _runElapsed.Text = "已用 0 秒";
            _resultBanner.Visibility = Visibility.Collapsed;
            _openDirBtn.Visibility = Visibility.Collapsed;
            _runCurrent.Text = it.Name;
            it.IsRunning = true;
            it.Progress = 0;
            it.SetStatus(_runIndeterminate ? "处理中…" : "压缩中 0%", Pal.Accent);
            if (_runTimer == null)
            {
                _runTimer = new System.Windows.Threading.DispatcherTimer();
                _runTimer.Interval = TimeSpan.FromMilliseconds(500);
                _runTimer.Tick += (s, e) => UpdateRunTime();
            }
            _lastElapsed = TimeSpan.Zero;
            _runWatch = System.Diagnostics.Stopwatch.StartNew();
            _runTimer.Start();
            if (_runIndeterminate) SetTaskbarIndeterminate();
            else SetTaskbarProgress(0);

            string outPath = null;
            int exit = -1;
            bool canceled = false;
            var log = new StringBuilder();
            try
            {
                string ext = MediaEngine.OutputExtension(it);
                string dir = _cfg.OutputMode == "custom" && Directory.Exists(_cfg.OutputDir)
                    ? _cfg.OutputDir : Path.GetDirectoryName(it.Path);
                Directory.CreateDirectory(dir);
                string baseName = Path.GetFileNameWithoutExtension(it.Path) + "_compressed";
                outPath = GetUniquePath(dir, baseName, ext);
            }
            catch (Exception ex)
            {
                log.AppendLine(ex.ToString());
                outPath = null;
            }

            string forceBackend = null;
            try
            {
                if (!string.IsNullOrEmpty(outPath))
                {
                    var token = _cts.Token;
                    for (int attempt = 0; attempt < 2; attempt++)
                    {
                        exit = await Task.Run(() => _engine.Encode(it, outPath, frac =>
                        {
                            Dispatcher.Invoke(() =>
                            {
                                _runFraction = frac;
                                int pct = (int)Math.Round(frac * 100);
                                it.Progress = pct;
                                it.StatusText = "压缩中 " + pct + "%";
                                _overallProgress.Value = pct;
                                _runPercent.Text = pct + "%";
                                SetTaskbarProgress(frac);
                                UpdateRunTime();
                            });
                        }, token, log, forceBackend));

                        canceled = token.IsCancellationRequested;
                        if (canceled || exit == 0) break;

                        string usedBackend = MediaEngine.ResolveBackend(it, forceBackend);
                        bool hwFailed = MediaEngine.IsHardwareBackend(usedBackend) &&
                            IsHardwareEncoderError(log.ToString());
                        if (attempt == 0 && hwFailed && it.IsVideo && _engine.HasX265)
                        {
                            TryDelete(outPath);
                            forceBackend = "x265";
                            log.AppendLine("GPU encoder failed; falling back to libx265.");
                            _runCurrent.Text = "GPU 编码不可用，已自动切换 CPU 重试：" + it.Name;
                            it.SetStatus("GPU 失败，回退 CPU…", Pal.Orange);
                            _runFraction = 0;
                            _overallProgress.Value = 0;
                            _runPercent.Text = "0%";
                            SetTaskbarProgress(0);
                            UpdateRunTime();
                            continue;
                        }
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                log.AppendLine(ex.ToString());
            }

            it.IsRunning = false;
            _running = false;
            if (_runTimer != null) _runTimer.Stop();
            if (_runWatch != null)
            {
                _runWatch.Stop();
                _lastElapsed = _runWatch.Elapsed;
            }
            _overallProgress.IsIndeterminate = false;
            _cancelBtn.Visibility = Visibility.Collapsed;
            _runPanel.Visibility = Visibility.Collapsed;
            _summaryPanel.Visibility = Visibility.Visible;
            _startBtn.Visibility = Visibility.Visible;
            _overallProgress.Value = 100;

            if (canceled)
            {
                TryDelete(outPath);
                it.Done = false;
                it.SetStatus("已取消", Pal.Text3);
                ShowResult("已取消，未保留输出文件。已运行 " + FormatElapsed(_lastElapsed) + "。", Pal.Text2, false);
                SetTaskbarState(System.Windows.Shell.TaskbarItemProgressState.Paused, 0, "[已取消]");
                ClearTaskbarLater();
                return;
            }

            if (exit != 0 || !File.Exists(outPath))
            {
                TryDelete(outPath);
                it.Done = false;
                it.SetStatus("失败（退出码 " + exit + "）", Pal.Red);
                ShowResult("压缩失败（退出码 " + exit + "，耗时 " + FormatElapsed(_lastElapsed) +
                           "）。可尝试更换编码器、降低参数，或查看 ffmpeg 日志。", Pal.Red, false);
                SetTaskbarState(System.Windows.Shell.TaskbarItemProgressState.Error, 1, "[失败]");
                ClearTaskbarLater();
                try
                {
                    string logPath = Path.Combine(Path.GetTempPath(), "myzip_last_error.log");
                    File.WriteAllText(logPath, log.ToString());
                }
                catch { }
                return;
            }

            long outSize = new FileInfo(outPath).Length;
            bool noGain = _cfg.SkipIfLarger && outSize >= it.Size * 0.98;
            if (noGain)
            {
                TryDelete(outPath);
                it.Done = true;
                it.OutputPath = null;
                it.OutputSize = 0;
                it.Progress = 0;
                it.SetStatus("已跳过：压缩后无明显收益", Pal.Orange);
                it.Recommendation = "本次压缩收益不足 2%，已按设置删除输出，实际耗时 " + FormatElapsed(_lastElapsed) +
                                    "。可提高视频 CRF / 降低分辨率，或更换图片格式与分辨率后重试。";
                ShowResult("压缩后没有明显变小（<2%），已按设置删除输出。原文件未改动。耗时 " + FormatElapsed(_lastElapsed) + "。", Pal.Orange, false);
                SetTaskbarState(System.Windows.Shell.TaskbarItemProgressState.Paused, 1, "[已跳过]");
                ClearTaskbarLater();
            }
            else
            {
                it.Done = true;
                it.OutputPath = outPath;
                it.OutputSize = outSize;
                it.Progress = 100;
                int pct = (int)Math.Round((1 - (double)outSize / it.Size) * 100);
                it.SetStatus("已完成 · 减小 " + Math.Max(0, pct) + "%", Pal.Green);
                // 用真实结果替换估算展示
                it.EstimatedBytes = outSize;
                it.EstSizeText = FileItem.FormatSize(outSize);
                it.EstRatioText = "实际减小 " + Math.Max(0, pct) + "%";
                it.EstTimeText = "实际耗时 " + FormatElapsed(_lastElapsed);
                it.Recommendation = "已按「" + MediaEngine.PlanDescription(it) + "」完成，实际减小 " +
                                    Math.Max(0, pct) + "%，耗时 " + FormatElapsed(_lastElapsed) +
                                    "。可调整参数后重新压缩。";
                string msg = "压缩完成：" + FileItem.FormatSize(it.Size) + " → " + FileItem.FormatSize(outSize) +
                             "（减小 " + Math.Max(0, pct) + "%），耗时 " + FormatElapsed(_lastElapsed);
                ShowResult(msg, Pal.Green, true);
                _openDirBtn.Visibility = Visibility.Visible;
                SetTaskbarState(System.Windows.Shell.TaskbarItemProgressState.Normal, 1, "[完成]");
                ClearTaskbarLater();
            }
            UpdateSummary();
        }

        private void UpdateRunTime()
        {
            if (_runWatch == null || _runElapsed == null) return;
            TimeSpan elapsed = _runWatch.Elapsed;
            string text = "已用 " + FormatElapsed(elapsed);

            if (!_runIndeterminate && _runFraction > 0.02 && _runFraction < 0.995)
            {
                double remainSec = elapsed.TotalSeconds * (1.0 - _runFraction) / _runFraction;
                if (remainSec >= 0.8)
                    text += " · 剩余约 " + FormatElapsed(TimeSpan.FromSeconds(remainSec));
            }
            _runElapsed.Text = text;

            if (TaskbarItemInfo != null && _running)
            {
                if (_runIndeterminate)
                {
                    TaskbarItemInfo.ProgressState = System.Windows.Shell.TaskbarItemProgressState.Indeterminate;
                    Title = "[处理中 · " + FormatElapsed(elapsed) + "] " + _baseTitle;
                }
                else
                {
                    int pct = (int)Math.Round(Math.Max(0, Math.Min(1, _runFraction)) * 100);
                    TaskbarItemInfo.ProgressState = System.Windows.Shell.TaskbarItemProgressState.Normal;
                    TaskbarItemInfo.ProgressValue = _runFraction;
                    Title = "[" + pct + "% · " + FormatElapsed(elapsed) + "] " + _baseTitle;
                }
            }
        }

        private static string FormatElapsed(TimeSpan t)
        {
            if (t.TotalSeconds < 0) t = TimeSpan.Zero;
            if (t.TotalSeconds < 10) return t.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + " 秒";
            if (t.TotalMinutes < 1) return ((int)t.TotalSeconds) + " 秒";
            if (t.TotalHours < 1) return ((int)t.TotalMinutes) + ":" + t.Seconds.ToString("00");
            return ((int)t.TotalHours) + ":" + t.Minutes.ToString("00") + ":" + t.Seconds.ToString("00");
        }

        private void SetTaskbarIndeterminate()
        {
            if (TaskbarItemInfo == null) return;
            TaskbarItemInfo.ProgressState = System.Windows.Shell.TaskbarItemProgressState.Indeterminate;
            TaskbarItemInfo.ProgressValue = 0;
            Title = "[处理中] " + _baseTitle;
        }

        private void SetTaskbarProgress(double frac)
        {
            if (TaskbarItemInfo == null) return;
            if (frac < 0) frac = 0;
            if (frac > 1) frac = 1;
            _runFraction = frac;
            TaskbarItemInfo.ProgressState = System.Windows.Shell.TaskbarItemProgressState.Normal;
            TaskbarItemInfo.ProgressValue = frac;
            Title = "[" + (int)Math.Round(frac * 100) + "%] " + _baseTitle;
        }

        private void SetTaskbarState(System.Windows.Shell.TaskbarItemProgressState state, double value, string titlePrefix)
        {
            if (TaskbarItemInfo == null) return;
            TaskbarItemInfo.ProgressState = state;
            TaskbarItemInfo.ProgressValue = Math.Max(0, Math.Min(1, value));
            Title = titlePrefix + " " + _baseTitle;
        }

        private async void ClearTaskbarLater()
        {
            try
            {
                await Task.Delay(8000);
                if (!_running && TaskbarItemInfo != null)
                {
                    TaskbarItemInfo.ProgressState = System.Windows.Shell.TaskbarItemProgressState.None;
                    TaskbarItemInfo.ProgressValue = 0;
                    Title = _baseTitle;
                }
            }
            catch { }
        }

        private static bool IsHardwareEncoderError(string logText)
        {
            if (string.IsNullOrEmpty(logText)) return false;
            return logText.Contains("Error while opening encoder") ||
                   logText.Contains("Cannot load") ||
                   logText.Contains("not supported") ||
                   logText.Contains("No usable") ||
                   logText.Contains("initialization failed") ||
                   logText.Contains("Function not implemented") ||
                   logText.Contains("Generic error in an external library") ||
                   logText.Contains("format negotiation failed") ||
                   logText.Contains("Error submitting video frame") ||
                   logText.Contains("Driver does not support");
        }

        private void ShowResult(string text, Brush color, bool canOpen)
        {
            _resultBanner.Visibility = Visibility.Visible;
            _resultText.Text = text;
            _resultText.Foreground = color;
            _resultBanner.Background = canOpen ? Pal.GreenSoft : Pal.OrangeSoft;
            if (color == Pal.Red) _resultBanner.Background = Pal.RedSoft;
        }

        private static string GetUniquePath(string dir, string baseName, string ext)
        {
            string candidate = Path.Combine(dir, baseName + ext);
            int i = 2;
            while (File.Exists(candidate))
            {
                candidate = Path.Combine(dir, baseName + " (" + i + ")" + ext);
                i++;
            }
            return candidate;
        }

        private static void TryDelete(string p)
        {
            try { if (!string.IsNullOrEmpty(p) && File.Exists(p)) File.Delete(p); }
            catch { }
        }

        private void OpenOutputDir()
        {
            try
            {
                string target = _item != null ? _item.OutputPath : null;
                if (!string.IsNullOrEmpty(target) && File.Exists(target))
                {
                    Process.Start("explorer.exe", "/select,\"" + target + "\"");
                    return;
                }
                string dir = _cfg.OutputMode == "custom" ? _cfg.OutputDir :
                    (_item != null ? Path.GetDirectoryName(_item.Path) : "");
                if (Directory.Exists(dir)) Process.Start("explorer.exe", "\"" + dir + "\"");
            }
            catch { }
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            try { if (_cts != null) _cts.Cancel(); } catch { }
            base.OnClosing(e);
        }
    }

    public class App : Application
    {
        [STAThread]
        public static void Main()
        {
            var app = new App();
            app.Run();
        }

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            DispatcherUnhandledException += (s, args) =>
            {
                try
                {
                    File.AppendAllText(Path.Combine(Path.GetTempPath(), "myzip_error.log"),
                        DateTime.Now + "\n" + args.Exception + "\n\n");
                }
                catch { }
                MessageBox.Show("程序出现异常：\n" + args.Exception.Message, "MyZip",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                args.Handled = true;
            };

            try
            {
                var asm = Assembly.GetExecutingAssembly();
                foreach (var name in asm.GetManifestResourceNames())
                {
                    if (name.EndsWith("Styles.xaml", StringComparison.OrdinalIgnoreCase))
                    {
                        using (var stream = asm.GetManifestResourceStream(name))
                        {
                            var rd = (ResourceDictionary)System.Windows.Markup.XamlReader.Load(stream);
                            Resources.MergedDictionaries.Add(rd);
                        }
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                try { File.AppendAllText(Path.Combine(Path.GetTempPath(), "myzip_error.log"), "styles: " + ex + "\n"); }
                catch { }
            }

            if (e.Args.Length > 0 && e.Args[0] == "--check")
            {
                try
                {
                    var eng = new MediaEngine();
                    eng.Ffmpeg = MediaEngine.FindFfmpeg(AppConfig.Load().FfmpegPath);
                    if (eng.Ffmpeg != null) eng.DetectEncoders();
                    File.WriteAllText(Path.Combine(Path.GetTempPath(), "myzip_check.txt"),
                        "ffmpeg=" + eng.Ffmpeg + "\nffprobe=" + eng.Ffprobe +
                        "\nx265=" + eng.HasX265 + " nvenc=" + eng.HasNvenc +
                        " qsv=" + eng.HasQsv + " amf=" + eng.HasAmf + " mfHevc=" + eng.HasMfHevc +
                        " webp=" + eng.HasWebp + "\nbestHevcHw=" + MediaEngine.WorkingHevcHw +
                        "\nnvencIssue=" + MediaEngine.NvencIssue +
                        "\nqsvIssue=" + MediaEngine.QsvIssue +
                        "\nnote=" + MediaEngine.HwNote + "\n");
                }
                catch (Exception ex)
                {
                    File.WriteAllText(Path.Combine(Path.GetTempPath(), "myzip_check.txt"), ex.ToString());
                }
                Shutdown();
                return;
            }

            var win = new MainWindow();
            MainWindow = win;
            win.Show();

            var initial = e.Args.Where(a => !a.StartsWith("--", StringComparison.Ordinal)).ToList();
            if (initial.Count > 0) win.LoadInitialPaths(initial);
        }
    }
}
