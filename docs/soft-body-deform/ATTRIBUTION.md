# Attribution

The soft-chest deformation in this project follows the working principle of the RimWorld mod **Body Soft Physics**.

- Steam Workshop author: **SANGUO**
- Workshop id: `3850963449`
- Author named in the mod `About.xml`: **Sideria**
- Package id: `sideria.bodyphysics`
- Source repository: https://github.com/sanguodxj-byte/Bodyphysics
- GitHub account: `sanguodxj-byte`

The repository has no license file, and GitHub does not report a license. No license was granted for reuse.

A local clone used only for reading sits in `docs/soft-body-deform/_study/` and is gitignored so that unlicensed source is not committed.

SS14 code in `Content.Client/_Arcane/ERP/OrgansAppearance/SoftDeform/` is an independent implementation for Robust Toolbox. It reuses the principle: UV envelopes per facing, four skin weights (left/right root and tip), damped root/tip motion, and vertex displacement of the breast sprite. RimWorld XML profiles, mesh assets, Harmony patches, and Unity runtime code are not copied into the game.

Human breast sprites remain under their own RSI license (`CC-BY-SA-4.0`, copyright `bulbo44kkey`).
