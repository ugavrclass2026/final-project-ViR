using System;
using UnityEngine;

// Add to the parent of avatar-player.fbx. Does not require a rig or input package.
[DisallowMultipleComponent]
public sealed class AvatarAppearance : MonoBehaviour
{
    public enum Skin { Porcelain, Peach, Tan, Brown, Deep }
    public enum Hair { Espresso, Brown, Blond, Auburn, Silver }
    public enum Eyes { Brown, Blue, Green, Hazel, Gray }
    public enum Shirt { Forest, Coral, Blue, Plum, Gold }
    public enum Hairstyle { crop, sweep, curls, bob, bun, none, @long, ponytail, pigtails }
    // The first five are on the photo booth shelf; the rest are claw-machine prizes (won, not picked).
    public enum Accessory { none, headband, glasses, sunglasses, bow, partyhat, necklace, crown, catears, earrings, bowtie }
    public Skin skin = Skin.Peach;
    public Hair hair = Hair.Espresso;
    public Eyes eyes = Eyes.Brown;
    public Shirt shirt = Shirt.Forest;
    public Hairstyle hairstyle = Hairstyle.sweep;
    [Tooltip("Accessories worn, one bit per Accessory value (bit 1 = headband, …). Any combination.")]
    public int accessories;

    public bool Has(Accessory a) => a != Accessory.none && (accessories & (1 << (int)a)) != 0;

    /// <summary>Put an accessory on or take it off. Glasses and sunglasses replace each other.</summary>
    public void Wear(Accessory a, bool on)
    {
        if (a == Accessory.none) { if (on) accessories = 0; return; }
        if (on)
        {
            if (a == Accessory.glasses) accessories &= ~(1 << (int)Accessory.sunglasses);
            if (a == Accessory.sunglasses) accessories &= ~(1 << (int)Accessory.glasses);
            accessories |= 1 << (int)a;
        }
        else accessories &= ~(1 << (int)a);
    }
    [Range(85, 115)] public int height = 100;
    [Tooltip("Enable only when intentionally tinting a painted texture. Defaults to flat avatar colors.")]
    public bool keepPaintedTextures;

    static readonly string[] SkinColors = { "#f5d8c3", "#e8b38e", "#c58c62", "#925f42", "#593a2c" };
    static readonly string[] HairColors = { "#302622", "#704a32", "#d5ad61", "#a34e32", "#c4c6c5" };
    static readonly string[] EyeColors = { "#65402c", "#407da6", "#56805a", "#9a7c3b", "#75818a" };
    static readonly string[] ShirtColors = { "#406c57", "#d37360", "#4d79b3", "#89648d", "#cfaa4d" };
    Transform body, head, appearanceScale;
    Vector3 originalAppearanceScale;
    float originalHeadY;
    Vector3 originalBodyScale;
    bool initialized;

    void Awake() { Apply(); }
    void OnValidate() { if (Application.isPlaying) Apply(); }

    void Initialize()
    {
        if (initialized) return;
        foreach (Transform part in GetComponentsInChildren<Transform>(true))
        {
            if (part.name == "AppearanceScale") appearanceScale = part;
            if (part.name == "Body") body = part;
            if (part.name == "Head") head = part;
        }
        if (appearanceScale) originalAppearanceScale = appearanceScale.localScale;
        if (head) originalHeadY = head.localPosition.y;
        if (body) originalBodyScale = body.localScale;
        initialized = true;
    }

    [ContextMenu("Apply Appearance")]
    public void Apply()
    {
        Initialize();
        height = Mathf.Clamp(height, 85, 115);
        foreach (Transform part in GetComponentsInChildren<Transform>(true))
            if (part.name.StartsWith("Hair_", StringComparison.Ordinal))
                part.gameObject.SetActive(part.name == "Hair_" + hairstyle);
            else if (part.name.StartsWith("HairPart_", StringComparison.Ordinal))
                part.gameObject.SetActive(part.name.StartsWith("HairPart_" + hairstyle + "_", StringComparison.Ordinal));
            else if (part.name.StartsWith("Acc_", StringComparison.Ordinal))
                part.gameObject.SetActive(Enum.TryParse(part.name.Substring(4), out Accessory acc) &&
                    (acc == Accessory.none ? accessories == 0 : Has(acc)));
        foreach (Renderer renderer in GetComponentsInChildren<Renderer>(true))
        {
            Material[] materials = renderer.sharedMaterials;
            for (int i = 0; i < materials.Length; i++)
            {
                Material material = materials[i];
                if (!material) continue;
                string role = material.name.Split('.')[0].Replace(" (Instance)", "").ToLowerInvariant();
                Color tint;
                if (role == "skin" || role.EndsWith("_skin")) tint = Parse(SkinColors, (int)skin);
                else if (role == "hair") tint = Parse(HairColors, (int)hair);
                else if (role == "eyes") tint = Parse(EyeColors, (int)eyes);
                else if (role == "shirt" || role.EndsWith("_shirt")) tint = Parse(ShirtColors, (int)shirt);
                else continue;
                var block = new MaterialPropertyBlock();
                renderer.GetPropertyBlock(block, i);
                block.SetColor("_BaseColor", tint);
                block.SetColor("_Color", tint);
                if (!keepPaintedTextures)
                {
                    block.SetTexture("_BaseMap", Texture2D.whiteTexture);
                    block.SetTexture("_MainTex", Texture2D.whiteTexture);
                }
                renderer.SetPropertyBlock(block, i);
            }
        }
        float factor = height / 100f;
        if (appearanceScale) appearanceScale.localScale = originalAppearanceScale * factor;
        if (body) body.localScale = new Vector3(originalBodyScale.x, originalBodyScale.y * factor, originalBodyScale.z);
        if (head) { Vector3 p = head.localPosition; p.y = originalHeadY * factor; head.localPosition = p; }
    }

    static Color Parse(string[] palette, int index)
    {
        ColorUtility.TryParseHtmlString(palette[Mathf.Clamp(index, 0, palette.Length - 1)], out Color color);
        return color;
    }

    // UI Dropdown/Slider compatible methods. Values follow the enum order above.
    public void SetSkin(int value) { skin = (Skin)Mathf.Clamp(value, 0, 4); Apply(); }
    public void SetHair(int value) { hair = (Hair)Mathf.Clamp(value, 0, 4); Apply(); }
    public void SetEyes(int value) { eyes = (Eyes)Mathf.Clamp(value, 0, 4); Apply(); }
    public void SetShirt(int value) { shirt = (Shirt)Mathf.Clamp(value, 0, 4); Apply(); }
    public void SetHairstyle(int value) { hairstyle = (Hairstyle)Mathf.Clamp(value, 0, 8); Apply(); }
    public void SetHeight(float value) { height = Mathf.RoundToInt(value); Apply(); }
    public void ToggleAccessory(int value) { var a = (Accessory)Mathf.Clamp(value, 0, (int)Accessory.bowtie); Wear(a, !Has(a)); Apply(); }

    [Serializable]
    class Settings { public int version = 1; public string skin, hair, eyes, shirt, hairstyle, accessory, accessories; public int height = 100; }

    string AccessoryList()
    {
        var names = new System.Collections.Generic.List<string>();
        foreach (Accessory a in Enum.GetValues(typeof(Accessory))) if (Has(a)) names.Add(a.ToString());
        return string.Join(",", names);
    }

    public string ExportSettings() => JsonUtility.ToJson(new Settings {
        skin = skin.ToString(), hair = hair.ToString(), eyes = eyes.ToString(),
        shirt = shirt.ToString(), hairstyle = hairstyle.ToString(), accessories = AccessoryList(), height = height
    });

    public void ImportSettings(string json)
    {
        Settings settings;
        try { settings = JsonUtility.FromJson<Settings>(json); }
        catch (ArgumentException) { Debug.LogWarning("Invalid avatar settings JSON.", this); return; }
        if (settings == null || settings.version != 1) return;
        skin = Read(settings.skin, skin); hair = Read(settings.hair, hair);
        eyes = Read(settings.eyes, eyes); shirt = Read(settings.shirt, shirt);
        hairstyle = Read(settings.hairstyle, hairstyle); height = Mathf.Clamp(settings.height,85,115);
        // "accessories" is a comma list; older saves have a single "accessory", or none at all
        accessories = 0;
        string list = !string.IsNullOrEmpty(settings.accessories) ? settings.accessories : settings.accessory;
        if (!string.IsNullOrEmpty(list))
            foreach (var name in list.Split(','))
                if (Enum.TryParse(name.Trim(), false, out Accessory a) && Enum.IsDefined(typeof(Accessory), a)) Wear(a, true);
        Apply();
    }

    static T Read<T>(string name, T fallback) where T : struct
    {
        return Enum.TryParse<T>(name, false, out T value) && Enum.IsDefined(typeof(T), value) ? value : fallback;
    }
}
