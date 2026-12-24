# Changelog

## 1.0.0

- Setup window under VSU › Setup Saber Offset with the VSU logo and one Apply button. Apply sets up, updates in place and
  removes the setup when Simple and Advanced are both off. Ctrl+Z undoes each Apply.
- Simple and Advanced on their own or together. Simple has three slots that move both sabers together, Advanced has
  three slots with a Left and a Right menu. Only the chosen menus, layers and parameters are added.
- Sabers toggle in the menu that shows or hides the saber slots. Saber models are switched on when they move in.
- Enable in every slot and hand menu, and an icon on every menu entry.
- Offset ranges of ±0.2 m, ±180° and 0.5 to 1.5. Slot values are saved on the avatar.
- VSU match markers at the blade start with the tags `VSU.SaberL` / `VSU.SaberR`, `VSU.Match1` and `VSU.Match2`. The
  marker's Z scale is the blade length.
- Works with Trick Saber in VSU: the sabers on your avatar fly and spin along (Avatars SDK 3.10.6 or newer).
- Check for Updates button in the setup window that looks for a newer release on GitHub.
- Synced bits are counted by the installed Avatars SDK, so newer SDKs with custom bit widths work without warnings.
- Works on avatars that are prefabs. Apply unpacks the prefab in the scene when your sabers are part of it.
- The setup window tells you when a saber can't follow: no saber picked, its own constraint, or bones outside of it.
