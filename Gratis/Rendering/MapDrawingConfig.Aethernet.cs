namespace Gratis.Rendering;

public partial class MapDrawingConfig {
    // Replaces the game's own aethernet list with the Gratis window while a Gratis look is chosen.
    public bool UseAethernetWindow = true;
    public void ResetAethernet() => UseAethernetWindow = true;
}
