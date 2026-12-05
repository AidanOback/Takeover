using UnityEngine;
using Unity.Netcode;

// The face on a player's screen-head: a small grid of coloured pixels. Each player paints their own and everyone sees it.
public class PixelFace : NetworkBehaviour
{
    [Header("Screen")]
    [SerializeField] private Renderer screenRenderer;

    [Header("Face Resolution")]
    [SerializeField] private int width = 32;
    [SerializeField] private int height = 24;

    private Texture2D faceTexture;
    private Material screenMaterial;

    private byte[] faceData;
    private NetworkList<byte> networkFaceData;

    public int Width => width;
    public int Height => height;

    private readonly Color32[] palette =
    {
        new Color32(0, 0, 0, 255),
        new Color32(255, 255, 255, 255),
        new Color32(160, 160, 160, 255),
        new Color32(70, 70, 70, 255),

        new Color32(230, 50, 50, 255),
        new Color32(255, 130, 40, 255),
        new Color32(255, 220, 50, 255),
        new Color32(170, 255, 40, 255),

        new Color32(40, 190, 70, 255),
        new Color32(30, 170, 150, 255),
        new Color32(40, 220, 220, 255),
        new Color32(90, 180, 255, 255),

        new Color32(50, 90, 230, 255),
        new Color32(25, 45, 110, 255),
        new Color32(130, 70, 210, 255),
        new Color32(220, 50, 210, 255),

        new Color32(255, 100, 170, 255),
        new Color32(255, 175, 210, 255),
        new Color32(125, 75, 40, 255),
        new Color32(205, 150, 100, 255),

        new Color32(235, 215, 170, 255),
        new Color32(220, 170, 50, 255),
        new Color32(130, 235, 190, 255),
        new Color32(195, 160, 240, 255)
    };

    // Creates the shared pixel list and the picture the face is drawn on.
    private void Awake()
    {
        networkFaceData =
            new NetworkList<byte>();

        CreateFaceTexture();
    }

    // Runs when the player appears on the network: load your saved face and show everyone's.
    public override void OnNetworkSpawn()
    {
        networkFaceData.OnListChanged +=
            OnNetworkFaceChanged;

        if (
            IsServer &&
            networkFaceData.Count == 0
        )
        {
            CreateDefaultNetworkFace();
        }

        if (
            networkFaceData.Count ==
            width * height
        )
        {
            CopyNetworkDataToLocal();
            RefreshTexture();
        }

        LoadSavedFace();
    }

    // The face you last drew is kept on this computer and comes with you to every game.
    private const string SavedFaceKey = "Takeover.Face";

    // A face with no player behind it: the title screen draws on one before you are in a game. It starts as the
    // face saved on this computer and is only ever saved back there.
    public bool Offline { get; private set; }
    // Your own player's face, or the title screen's.
    public bool CanEdit => Offline || Team.IsMine(this);

    // Makes a face that is not on any player, so you can edit your face from the title screen.
    public static PixelFace CreateOffline()
    {
        var face = new GameObject("Saved face (not in a game)").AddComponent<PixelFace>();
        face.Offline = true;
        face.faceData = face.DefaultFace();
        byte[] saved = face.SavedFace();
        if (saved != null) face.ApplyCustomFace(saved);
        face.RefreshTexture();
        return face;
    }

    // The face you saved last time, or nothing.
    private byte[] SavedFace()
    {
        string saved = PlayerPrefs.GetString(SavedFaceKey, "");
        if (string.IsNullOrEmpty(saved)) return null;
        try
        {
            byte[] data = System.Convert.FromBase64String(saved);
            return data.Length == width * height ? data : null;
        }
        catch (System.FormatException) { return null; }
    }

    // Puts your saved face on when you join.
    private void LoadSavedFace()
    {
        if (!Team.IsMine(this) || Application.isBatchMode) return;
        byte[] data = SavedFace();
        if (data == null) return;
        ApplyCustomFace(data);
        SubmitFaceServerRpc(faceData);
    }

    // Host: give a bot one of the built-in faces. (It has no player to draw one.)
    public void ServerSetBotFace(int preset)
    {
        if (!IsServer || !IsSpawned) return;
        if (faceData == null || faceData.Length != width * height) faceData = new byte[width * height];
        BuildPreset(faceData, Mathf.Abs(preset) % BuiltInPresets);
        RefreshTexture();
        networkFaceData.Clear();
        for (int i = 0; i < faceData.Length; i++) networkFaceData.Add(faceData[i] < palette.Length ? faceData[i] : (byte)1);
    }
    private const int BuiltInPresets = 5;

    // Saves your face on this computer.
    private void SaveFace()
    {
        if (!CanEdit || Application.isBatchMode || faceData == null) return;
        PlayerPrefs.SetString(SavedFaceKey, System.Convert.ToBase64String(faceData));
        PlayerPrefs.Save();
    }

    // Stops listening for face changes when the player leaves the network.
    public override void OnNetworkDespawn()
    {
        networkFaceData.OnListChanged -=
            OnNetworkFaceChanged;
    }

    // Creates the blank picture the pixels are drawn on.
    private void CreateFaceTexture()
    {
        faceTexture =
            new Texture2D(
                width,
                height,
                TextureFormat.RGBA32,
                false
            );

        faceTexture.filterMode =
            FilterMode.Point;

        faceTexture.wrapMode =
            TextureWrapMode.Clamp;

        // (A face with no body, on the title screen, has no screen to show on.)
        if (screenRenderer != null) ShowOnScreen();

        faceData =
            new byte[width * height];

        FillArray(faceData, 1);

        RefreshTexture();
    }

    // Puts the picture on the player's screen-head.
    private void ShowOnScreen()
    {
        screenMaterial =
            screenRenderer.material;

        if (
            screenMaterial.HasProperty(
                "_BaseColor"
            )
        )
        {
            screenMaterial.SetColor(
                "_BaseColor",
                Color.white
            );
        }

        screenMaterial.mainTexture =
            faceTexture;

        if (
            screenMaterial.HasProperty(
                "_BaseMap"
            )
        )
        {
            screenMaterial.SetTexture(
                "_BaseMap",
                faceTexture
            );
        }
    }

    // Host: gives a new player the default face.
    private void CreateDefaultNetworkFace()
    {
        PushArrayToNetwork(
            DefaultFace()
        );
    }

    // Two eyes and a mouth: what you look like before you have drawn anything.
    private byte[] DefaultFace()
    {
        byte[] defaultFace =
            new byte[width * height];

        FillArray(defaultFace, 1);

        FillRectangleInArray(
            defaultFace,
            6, 15,
            4, 4,
            0
        );

        FillRectangleInArray(
            defaultFace,
            22, 15,
            4, 4,
            0
        );

        FillRectangleInArray(
            defaultFace,
            9, 7,
            14, 3,
            0
        );

        return defaultFace;
    }

    // Puts a ready-made face on.
    public void ApplyPreset(
        int presetIndex
    )
    {
        if (!CanEdit)
            return;

        BuildPreset(
            faceData,
            presetIndex
        );

        RefreshTexture();
    }

    // Draws one of the ready-made faces into a pixel array.
    private void BuildPreset(
        byte[] targetData,
        int presetIndex
    )
    {
        switch (presetIndex)
        {
            case 0:
                FillArray(targetData, 1);

                FillRectangleInArray(
                    targetData,
                    6, 15,
                    4, 4,
                    0
                );

                FillRectangleInArray(
                    targetData,
                    22, 15,
                    4, 4,
                    0
                );

                FillRectangleInArray(
                    targetData,
                    7, 16,
                    2, 2,
                    12
                );

                FillRectangleInArray(
                    targetData,
                    23, 16,
                    2, 2,
                    12
                );

                FillRectangleInArray(
                    targetData,
                    10, 6,
                    12, 2,
                    0
                );

                FillRectangleInArray(
                    targetData,
                    8, 8,
                    2, 2,
                    0
                );

                FillRectangleInArray(
                    targetData,
                    22, 8,
                    2, 2,
                    0
                );
                break;

            case 1:
                FillArray(targetData, 17);

                FillRectangleInArray(
                    targetData,
                    6, 15,
                    5, 3,
                    15
                );

                FillRectangleInArray(
                    targetData,
                    21, 15,
                    5, 3,
                    15
                );

                FillRectangleInArray(
                    targetData,
                    3, 10,
                    4, 2,
                    16
                );

                FillRectangleInArray(
                    targetData,
                    25, 10,
                    4, 2,
                    16
                );

                FillRectangleInArray(
                    targetData,
                    11, 6,
                    10, 2,
                    15
                );

                FillRectangleInArray(
                    targetData,
                    9, 8,
                    2, 2,
                    15
                );

                FillRectangleInArray(
                    targetData,
                    21, 8,
                    2, 2,
                    15
                );
                break;

            case 2:
                FillArray(targetData, 13);

                DrawX(
                    targetData,
                    5, 14,
                    6,
                    10
                );

                DrawX(
                    targetData,
                    21, 14,
                    6,
                    10
                );

                FillRectangleInArray(
                    targetData,
                    9, 6,
                    14, 2,
                    10
                );

                FillRectangleInArray(
                    targetData,
                    1, 1,
                    4, 2,
                    14
                );

                FillRectangleInArray(
                    targetData,
                    27, 21,
                    4, 2,
                    14
                );
                break;

            case 3:
                FillArray(targetData, 6);

                FillRectangleInArray(
                    targetData,
                    6, 15,
                    4, 4,
                    0
                );

                FillRectangleInArray(
                    targetData,
                    22, 15,
                    4, 4,
                    0
                );

                FillRectangleInArray(
                    targetData,
                    5, 20,
                    6, 2,
                    5
                );

                FillRectangleInArray(
                    targetData,
                    21, 20,
                    6, 2,
                    5
                );

                FillRectangleInArray(
                    targetData,
                    12, 5,
                    8, 7,
                    0
                );

                FillRectangleInArray(
                    targetData,
                    14, 5,
                    4, 2,
                    4
                );
                break;

            case 4:
                FillArray(targetData, 22);

                FillRectangleInArray(
                    targetData,
                    5, 15,
                    7, 3,
                    14
                );

                FillRectangleInArray(
                    targetData,
                    21, 16,
                    6, 3,
                    15
                );

                FillRectangleInArray(
                    targetData,
                    2, 12,
                    8, 1,
                    10
                );

                FillRectangleInArray(
                    targetData,
                    24, 12,
                    6, 1,
                    12
                );

                FillRectangleInArray(
                    targetData,
                    9, 6,
                    5, 2,
                    14
                );

                FillRectangleInArray(
                    targetData,
                    14, 7,
                    5, 2,
                    15
                );

                FillRectangleInArray(
                    targetData,
                    19, 6,
                    4, 2,
                    14
                );
                break;

            default:
                FillArray(
                    targetData,
                    1
                );
                break;
        }
    }

    // A copy of the face's pixels (used to save it).
    public byte[] GetFaceDataCopy()
    {
        if (faceData == null)
            return null;

        byte[] copy =
            new byte[faceData.Length];

        System.Array.Copy(
            faceData,
            copy,
            faceData.Length
        );

        return copy;
    }

    // Puts a saved face on.
    public void ApplyCustomFace(
        byte[] data
    )
    {
        if (!CanEdit)
            return;

        if (data == null)
            return;

        if (
            data.Length !=
            width * height
        )
        {
            Debug.LogWarning(
                "Custom face data was the wrong size."
            );

            return;
        }

        for (
            int i = 0;
            i < faceData.Length;
            i++
        )
        {
            byte paletteIndex =
                data[i];

            if (
                paletteIndex >=
                palette.Length
            )
            {
                paletteIndex = 1;
            }

            faceData[i] =
                paletteIndex;
        }

        RefreshTexture();
    }

    // A small picture of a ready-made face, for its button.
    public Texture2D CreatePresetPreview(
        int presetIndex
    )
    {
        byte[] previewData =
            new byte[width * height];

        BuildPreset(
            previewData,
            presetIndex
        );

        return CreatePreviewFromData(
            previewData
        );
    }

    // A small picture of any face data, for a save slot's button.
    public Texture2D CreatePreviewFromData(
        byte[] data
    )
    {
        if (data == null)
            return null;

        if (
            data.Length !=
            width * height
        )
            return null;

        Texture2D preview =
            new Texture2D(
                width,
                height,
                TextureFormat.RGBA32,
                false
            );

        preview.filterMode =
            FilterMode.Point;

        preview.wrapMode =
            TextureWrapMode.Clamp;

        for (
            int y = 0;
            y < height;
            y++
        )
        {
            for (
                int x = 0;
                x < width;
                x++
            )
            {
                int index =
                    GetArrayIndex(
                        x,
                        y
                    );

                byte paletteIndex =
                    data[index];

                if (
                    paletteIndex >=
                    palette.Length
                )
                {
                    paletteIndex = 1;
                }

                preview.SetPixel(
                    x,
                    y,
                    palette[paletteIndex]
                );
            }
        }

        preview.Apply();

        return preview;
    }

    // Paints one pixel.
    public void SetPixel(
        int x,
        int y,
        byte paletteIndex
    )
    {
        if (!CanEdit)
            return;

        if (
            !IsValidCoordinate(
                x,
                y
            )
        )
            return;

        if (
            paletteIndex >=
            palette.Length
        )
            return;

        int index =
            GetArrayIndex(
                x,
                y
            );

        faceData[index] =
            paletteIndex;

        faceTexture.SetPixel(
            x,
            y,
            palette[paletteIndex]
        );

        faceTexture.Apply();
    }

    // Wipes the face to the background colour.
    public void ClearFace()
    {
        if (!CanEdit)
            return;

        FillArray(
            faceData,
            1
        );

        RefreshTexture();
    }

    // Called when the editor closes: everyone in the game sees the new face, and it is saved on this computer.
    public void SubmitFaceToNetwork()
    {
        if (!CanEdit)
            return;

        if (!Offline)
        {
            SubmitFaceServerRpc(
                faceData
            );
        }

        SaveFace();
    }

    // Sends your finished face to the host, which checks it and passes it on to everyone.
    [ServerRpc]
    private void SubmitFaceServerRpc(
        byte[] newFaceData,
        ServerRpcParams rpcParams = default
    )
    {
        if (newFaceData == null)
            return;

        if (
            newFaceData.Length !=
            width * height
        )
            return;

        if (
            rpcParams.Receive
                .SenderClientId !=
            OwnerClientId
        )
            return;

        networkFaceData.Clear();

        for (
            int i = 0;
            i < newFaceData.Length;
            i++
        )
        {
            byte paletteIndex =
                newFaceData[i];

            if (
                paletteIndex >=
                palette.Length
            )
            {
                paletteIndex = 1;
            }

            networkFaceData.Add(
                paletteIndex
            );
        }
    }

    // The shared face changed: redraw it.
    private void OnNetworkFaceChanged(
        NetworkListEvent<byte> changeEvent
    )
    {
        if (
            networkFaceData.Count !=
            width * height
        )
            return;

        CopyNetworkDataToLocal();
        RefreshTexture();
    }

    // Copies the shared pixels into this machine's copy.
    private void CopyNetworkDataToLocal()
    {
        if (
            faceData == null ||
            faceData.Length !=
            width * height
        )
        {
            faceData =
                new byte[
                    width * height
                ];
        }

        for (
            int i = 0;
            i < faceData.Length;
            i++
        )
        {
            faceData[i] =
                networkFaceData[i];
        }
    }

    // Host: writes a whole face into the shared list.
    private void PushArrayToNetwork(
        byte[] data
    )
    {
        networkFaceData.Clear();

        for (
            int i = 0;
            i < data.Length;
            i++
        )
        {
            networkFaceData.Add(
                data[i]
            );
        }
    }

    // Redraws the picture from the pixels.
    private void RefreshTexture()
    {
        if (
            faceTexture == null ||
            faceData == null
        )
            return;

        for (
            int y = 0;
            y < height;
            y++
        )
        {
            for (
                int x = 0;
                x < width;
                x++
            )
            {
                int index =
                    GetArrayIndex(
                        x,
                        y
                    );

                byte paletteIndex =
                    faceData[index];

                if (
                    paletteIndex >=
                    palette.Length
                )
                {
                    paletteIndex = 1;
                }

                faceTexture.SetPixel(
                    x,
                    y,
                    palette[paletteIndex]
                );
            }
        }

        faceTexture.Apply();
    }

    // Draws an X shape (used by some ready-made faces).
    private void DrawX(
        byte[] data,
        int startX,
        int startY,
        int size,
        byte paletteIndex
    )
    {
        for (
            int i = 0;
            i < size;
            i++
        )
        {
            SetArrayPixel(
                data,
                startX + i,
                startY + i,
                paletteIndex
            );

            SetArrayPixel(
                data,
                startX + i,
                startY + size - 1 - i,
                paletteIndex
            );
        }
    }

    // Sets one pixel in an array, ignoring anything outside the grid.
    private void SetArrayPixel(
        byte[] data,
        int x,
        int y,
        byte paletteIndex
    )
    {
        if (
            !IsValidCoordinate(
                x,
                y
            )
        )
            return;

        data[
            GetArrayIndex(
                x,
                y
            )
        ] = paletteIndex;
    }

    // Fills a whole array with one colour.
    private void FillArray(
        byte[] data,
        byte paletteIndex
    )
    {
        for (
            int i = 0;
            i < data.Length;
            i++
        )
        {
            data[i] =
                paletteIndex;
        }
    }

    // Fills a rectangle in an array with one colour.
    private void FillRectangleInArray(
        byte[] data,
        int startX,
        int startY,
        int rectangleWidth,
        int rectangleHeight,
        byte paletteIndex
    )
    {
        for (
            int y = startY;
            y < startY +
                rectangleHeight;
            y++
        )
        {
            for (
                int x = startX;
                x < startX +
                    rectangleWidth;
                x++
            )
            {
                SetArrayPixel(
                    data,
                    x,
                    y,
                    paletteIndex
                );
            }
        }
    }

    // The colour for a palette number.
    public Color GetPaletteColor(
        int index
    )
    {
        if (
            index < 0 ||
            index >= palette.Length
        )
            return Color.white;

        return palette[index];
    }

    // How many colours the palette has.
    public int GetPaletteSize()
    {
        return palette.Length;
    }

    // Where pixel (x, y) sits in the flat pixel array.
    private int GetArrayIndex(
        int x,
        int y
    )
    {
        return y * width + x;
    }

    // Is (x, y) inside the grid?
    private bool IsValidCoordinate(
        int x,
        int y
    )
    {
        return
            x >= 0 &&
            x < width &&
            y >= 0 &&
            y < height;
    }

    // The picture the face is drawn on.
    public Texture2D GetTexture()
    {
        return faceTexture;
    }
}