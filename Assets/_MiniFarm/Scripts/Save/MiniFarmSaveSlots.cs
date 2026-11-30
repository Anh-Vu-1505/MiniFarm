using System;
using System.IO;
using UnityEngine;

namespace MiniFarm
{
    /// <summary>
    /// reads and removes the SAME five JSON slots used by the farming system.
    /// This is a thin index, not a second save system. No V4 save path is touched.
    /// </summary>
    public static class MiniFarmSaveSlots
    {
        public struct SlotInfo
        {
            public bool exists;
            public bool valid;
            public int day;
            public int gold;
            public string scene;
            public DateTime written;
        }

        private struct SlotCache
        {
            public bool ready;
            public long length;
            public DateTime writtenUtc;
            public SlotInfo info;
        }

        private static readonly SlotCache[] cache = new SlotCache[6];
        public const int SlotCount = 5;

        public static string PathFor(int slot)
        {
            if (slot < 1 || slot > SlotCount)
                throw new ArgumentOutOfRangeException(nameof(slot));
            return Path.Combine(Application.persistentDataPath,
                "minifarm_gd4_farming_slot_" + slot.ToString("00") + ".json");
        }

        public static void Invalidate(int slot)
        {
            if (slot >= 1 && slot <= SlotCount) cache[slot] = new SlotCache();
        }

        public static SlotInfo GetInfo(int slot)
        {
            SlotInfo empty = new SlotInfo { scene = "" };
            if (slot < 1 || slot > SlotCount) return empty;
            string path = PathFor(slot);
            FileInfo file = new FileInfo(path);
            if (!file.Exists)
            {
                if (cache[slot].ready && !cache[slot].info.exists) return cache[slot].info;
                cache[slot] = new SlotCache { ready = true, info = empty };
                return empty;
            }

            if (cache[slot].ready && cache[slot].length == file.Length &&
                cache[slot].writtenUtc == file.LastWriteTimeUtc)
                return cache[slot].info;

            SlotInfo info = new SlotInfo
            {
                exists = true,
                valid = false,
                scene = "",
                written = file.LastWriteTime
            };
            try
            {
                // A corrupted file is shown as unreadable, never deleted automatically.
                if (file.Length > 0 && file.Length < 8 * 1024 * 1024)
                {
                    MiniFarmFarmGameplay.GameSave save =
                        JsonUtility.FromJson<MiniFarmFarmGameplay.GameSave>(File.ReadAllText(path));
                    if (save != null && save.version == 1 && save.clockDay > 0 &&
                        save.cells != null && save.cells.Length == 12 &&
                        save.inventory != null &&
                        (save.scene == "MainFarm" || save.scene == "FarmHouse"))
                    {
                        info.valid = true;
                        info.day = save.clockDay;
                        info.gold = save.gold;
                        info.scene = save.scene;
                    }
                }
            }
            catch (Exception)
            {
                // Keep the slot visible so its owner may decide whether to delete it.
            }
            cache[slot] = new SlotCache
            {
                ready = true,
                length = file.Length,
                writtenUtc = file.LastWriteTimeUtc,
                info = info
            };
            return info;
        }

        public static int LatestValidSlot()
        {
            int latest = 0;
            DateTime last = DateTime.MinValue;
            for (int slot = 1; slot <= SlotCount; slot++)
            {
                SlotInfo info = GetInfo(slot);
                if (info.valid && info.written > last)
                {
                    latest = slot;
                    last = info.written;
                }
            }
            return latest;
        }

        public static string Describe(int slot)
        {
            SlotInfo info = GetInfo(slot);
            if (!info.exists) return "Ô " + slot + "  •  Trống";
            if (!info.valid) return "Ô " + slot + "  •  Không đọc được dữ liệu";
            return string.Format("Ô {0}  •  Ngày {1}  •  {2} xu", slot, info.day, info.gold);
        }

        /// <summary>
        /// Deletes only selected save slot and its automatic .bak/.tmp companions.
        /// Call this ONLY after a separate visible confirmation in the UI.
        /// </summary>
        public static bool DeleteConfirmed(int slot, out string message)
        {
            message = "";
            if (slot < 1 || slot > SlotCount)
            {
                message = "Số ô lưu không hợp lệ.";
                return false;
            }
            try
            {
                string path = PathFor(slot);
                string[] files = { path, path + ".bak", path + ".tmp" };
                foreach (string file in files)
                    if (File.Exists(file)) File.Delete(file);
                Invalidate(slot);
                message = "Đã xóa dữ liệu ô " + slot + ".";
                return true;
            }
            catch (Exception e)
            {
                Debug.LogError("[MiniFarm delete slot] " + e);
                Invalidate(slot);
                message = "Không thể xóa ô lưu. Kiểm tra quyền truy cập file.";
                return false;
            }
        }
    }
}
