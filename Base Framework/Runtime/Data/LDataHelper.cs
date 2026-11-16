//using OdinSerializer;
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Tidz
{
    public static class LDataHelper
    {
        static readonly Dictionary<string, byte[]> s_lastSaved = new Dictionary<string, byte[]>();

        static bool SameBytes(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
                if (a[i] != b[i]) return false;
            return true;
        }

        /// <summary>
        /// Save an object to disk using ES3.
        /// </summary>
        /// <typeparam name="T">Type of the data block.</typeparam>
        /// <param name="data">The instance to save.</param>
        /// <param name="fileName">The .es3 file name (e.g. "DataSettings.es3").</param>
        public static void SaveToDevice<T>(T data, string fileName) where T : class
        {
            try
            {
                byte[] bytes = ES3.Serialize<T>(data, new ES3Settings(fileName));
                if (s_lastSaved.TryGetValue(fileName, out var last) && SameBytes(last, bytes))
                    return;

                string key = typeof(T).Name;
                ES3.Save<T>(key, data, fileName);
                s_lastSaved[fileName] = bytes;
            }
            catch (Exception e)
            {
                Debug.LogError($"[LDataHelper] ES3 Save failed ({fileName}): {e}");
            }
        }

        /// <summary>
        /// Load an object from disk using ES3. Returns null if the file or key does not exist.
        /// </summary>
        /// <typeparam name="T">Type of the data block.</typeparam>
        /// <param name="fileName">The .es3 file name (e.g. "DataSettings.es3").</param>
        /// <returns>The deserialized instance, or null if none.</returns>
        public static T LoadFromDevice<T>(string fileName) where T : class
        {
            try
            {
                if (!ES3.FileExists(fileName))
                {
                    Debug.Log($"[LDataHelper] ES3 file '{fileName}' not found. Returning null.");
                    return null;
                }

                string key = typeof(T).Name;
                if (!ES3.KeyExists(key, fileName))
                {
                    Debug.Log($"[LDataHelper] Key '{key}' not found in '{fileName}'. Returning null.");
                    return null;
                }

                T data = ES3.Load<T>(key, fileName);
                if (data != null)
                    s_lastSaved[fileName] = ES3.Serialize<T>(data, new ES3Settings(fileName));
                return data;
            }
            catch (Exception e)
            {
                Debug.LogError($"[LDataHelper] ES3 Load failed ({fileName}): {e}");
                return null;
            }
        }

        /// <summary>
        /// Delete a single ES3 file from disk.
        /// </summary>
        /// <param name="fileName">The .es3 file name to delete.</param>
        public static void DeleteInDevice(string fileName)
        {
            s_lastSaved.Remove(fileName);
            try
            {
                if (ES3.FileExists(fileName))
                    ES3.DeleteFile(fileName);
                else
                    Debug.Log($"[LDataHelper] ES3 file '{fileName}' not found for deletion.");
            }
            catch (Exception e)
            {
                Debug.LogError($"[LDataHelper] ES3 DeleteFile failed ({fileName}): {e}");
            }
        }

        /// <summary>
        /// Delete all .es3 files in the ES3 default folder.
        /// </summary>
        public static void DeleteAllInDevice()
        {
            s_lastSaved.Clear();
            try
            {
                var path = Path.Combine(Application.persistentDataPath, "ES3Files");
                if (!Directory.Exists(path))
                    return;

                foreach (var file in new DirectoryInfo(path).GetFiles("*.es3"))
                    file.Delete();
            }
            catch (Exception e)
            {
                Debug.LogError($"[LDataHelper] DeleteAllInDevice failed: {e}");
            }
        }
    }
}