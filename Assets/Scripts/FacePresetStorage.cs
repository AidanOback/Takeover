using System;
using System.IO;
using UnityEngine;

// Keeps your saved faces in a small file on this computer, so they are still there next time you play.
public static class FacePresetStorage
{
    public const int CustomSlotCount = 10;

    private const int CurrentDataVersion = 1;
    private const string FileName = "face_presets.json";

    // What the file holds: a version number and one text entry per slot.
    [Serializable]
    private class SaveFile
    {
        public int dataVersion = CurrentDataVersion;
        public string[] slots = new string[CustomSlotCount];
    }

    private static SaveFile loadedData;
    private static bool hasLoaded = false;

    private static string FilePath
    {
        get
        {
            return Path.Combine(
                Application.persistentDataPath,
                FileName
            );
        }
    }

    // Reads the file the first time it is needed. A missing or broken file just means no saved faces.
    private static void EnsureLoaded()
    {
        if (hasLoaded)
            return;

        hasLoaded = true;

        if (!File.Exists(FilePath))
        {
            CreateEmptySave();
            SaveToDisk();
            return;
        }

        try
        {
            string json = File.ReadAllText(FilePath);

            loadedData =
                JsonUtility.FromJson<SaveFile>(json);

            if (loadedData == null)
            {
                CreateEmptySave();
            }

            EnsureSlotArray();
        }
        catch (Exception exception)
        {
            Debug.LogWarning(
                "Could not load face presets. Creating new preset data.\n" +
                exception.Message
            );

            CreateEmptySave();
        }
    }

    // Starts with every slot empty.
    private static void CreateEmptySave()
    {
        loadedData = new SaveFile();

        loadedData.dataVersion =
            CurrentDataVersion;

        loadedData.slots =
            new string[CustomSlotCount];

        for (int i = 0; i < loadedData.slots.Length; i++)
        {
            loadedData.slots[i] = "";
        }
    }

    // Makes sure there is exactly one entry for every slot.
    private static void EnsureSlotArray()
    {
        if (loadedData.slots == null)
        {
            loadedData.slots =
                new string[CustomSlotCount];

            return;
        }

        if (loadedData.slots.Length == CustomSlotCount)
            return;

        string[] oldSlots = loadedData.slots;

        loadedData.slots =
            new string[CustomSlotCount];

        int amountToCopy =
            Mathf.Min(
                oldSlots.Length,
                CustomSlotCount
            );

        for (int i = 0; i < amountToCopy; i++)
        {
            loadedData.slots[i] =
                oldSlots[i];
        }
    }

    // Is a face saved in this slot?
    public static bool HasPreset(int slotIndex)
    {
        EnsureLoaded();

        if (!IsValidSlot(slotIndex))
            return false;

        return !string.IsNullOrEmpty(
            loadedData.slots[slotIndex]
        );
    }

    // The face saved in a slot, or nothing if the slot is empty.
    public static byte[] LoadPreset(int slotIndex)
    {
        EnsureLoaded();

        if (!IsValidSlot(slotIndex))
            return null;

        string storedData =
            loadedData.slots[slotIndex];

        if (string.IsNullOrEmpty(storedData))
            return null;

        try
        {
            return Convert.FromBase64String(storedData);
        }
        catch
        {
            Debug.LogWarning(
                "Preset slot " +
                slotIndex +
                " contained invalid data."
            );

            return null;
        }
    }

    // Saves a face into a slot and writes the file.
    public static void SavePreset(
        int slotIndex,
        byte[] faceData
    )
    {
        EnsureLoaded();

        if (!IsValidSlot(slotIndex))
            return;

        if (faceData == null)
            return;

        loadedData.slots[slotIndex] =
            Convert.ToBase64String(faceData);

        SaveToDisk();
    }

    // Empties a slot and writes the file.
    public static void DeletePreset(
        int slotIndex
    )
    {
        EnsureLoaded();

        if (!IsValidSlot(slotIndex))
            return;

        loadedData.slots[slotIndex] = "";

        SaveToDisk();
    }

    // Writes everything to the file.
    private static void SaveToDisk()
    {
        try
        {
            string json =
                JsonUtility.ToJson(
                    loadedData,
                    true
                );

            File.WriteAllText(
                FilePath,
                json
            );
        }
        catch (Exception exception)
        {
            Debug.LogError(
                "Could not save face presets.\n" +
                exception.Message
            );
        }
    }

    // Is this a real slot number?
    private static bool IsValidSlot(
        int slotIndex
    )
    {
        return
            slotIndex >= 0 &&
            slotIndex < CustomSlotCount;
    }
}