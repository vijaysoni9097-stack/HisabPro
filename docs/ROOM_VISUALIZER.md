# Free room visualizer: setup and showroom guide

HisabERP for Windows and macOS includes **Gallery → select a product → Try in customer's room**. It automatically detects a floor or wall using AI on the computer, then applies the selected product's real tile/flooring texture or a paint colour.

**No OpenAI account, API key, credit card, Vercel AI Gateway, or paid AI usage is required.** Internet is needed only for a one-time public model download. Room photos are processed locally.

## First-time setup

1. Open the updated HisabERP desktop app and sign in as usual. Normal HisabERP activation/licensing is separate from this free AI feature.
2. Open **Gallery**, choose a product, and click **Try in customer's room**.
3. Import a JPG/PNG room photo, choose **Floor** or **Wall**, and tick **Enable free on-device AI**.
4. Click **Detect with free AI**. On first use the app downloads about **238 MB** from Hugging Face's public model repository. No sign-up is required. Keep the internet connected until the download completes; progress is shown in the window.
5. The app verifies the exact model size and SHA-256 hash before loading it. Interrupted or corrupt downloads are discarded and can be retried.
6. After setup, detection works offline on that computer. Changing products, editing the preview, comparing before/after and exporting also work locally.

Allow roughly 500 MB of disk space for setup/replacement and use a computer with adequate free memory; 8 GB RAM is recommended. CPU detection can take several seconds and will be slower on older computers. A GPU is not required. Windows may need Microsoft's free Visual C++ x64 runtime if its native dependencies are missing.

The model is cached per computer:

- Windows: `%LOCALAPPDATA%\HisabPro\models\room-upernet-v1.onnx`
- macOS: `~/Library/Application Support/HisabPro/models/room-upernet-v1.onnx`

To set up a showroom computer without internet, copy the verified model and `ROOM_AI_LICENSE.txt` from another installed computer into that folder. The app checks the model hash again. Do not rename an arbitrary model to this filename.

## Use it with a customer

1. Save tile/flooring products and optional photos in **Products & stock**. A straight-on, tightly cropped photo of one tile or a repeating material swatch gives the best preview.
2. Open the visualizer from that product's detail page in **Gallery**.
3. Import the customer's room photo. JPG/PNG files up to 10 MB and 40 megapixels are accepted. The app makes the photo upright and limits its longest edge to 1280 pixels. The original file is not overwritten.
4. Choose **Floor** or **Wall** and click **Detect with free AI**. AI chooses the largest connected visible area for that class. The object mask preserves areas it classifies as furniture or other objects.
5. Choose **Tiles / flooring** or **Paint**. Tiles use the catalog image; use **Import flat tile swatch** when that image includes a background, packaging or a complete room. Adjust tile rows, columns, grout and rotation. Paint starts with the product photo's centre colour; enter the manufacturer's six-digit hex colour for a closer match.
6. Review the result carefully. AI can miss visible floor, include rugs, or mistake parts of furniture for a wall. Its displayed confidence is a model score, not a guarantee of accuracy.
7. Use **Edit boundary** to drag the green points and trim the preview. **Keep AI object mask** preserves the detailed AI selection. To include areas AI missed, switch that mask off, adjust the outline, and use **Protect area** to drag rectangles over furniture or other regions that should remain original. Red outlines show protected rectangles. **Undo last protection** removes the most recent one; **Reset AI edges** restores the original detected geometry.
8. Use **Edit perspective** to drag the four blue corners in perimeter order. The free model estimates the visible surface; staff may need to align tile perspective, especially with oblique photos or several walls.
9. Switch products with the product selector. The room and detection stay in place. A custom swatch is reset when choosing another product. No new AI detection is required to compare products on the same surface.
10. Turn on **Before** to see the original. **Export preview** saves the rendered PNG without edit handles, even while Before is switched on. The photo is not attached to invoices or saved in the business database.
11. Close the window when finished. Room photos, masks and imported swatches are held in memory for that window. The public AI model stays cached for the next session.

## Preview limits

The free model performs semantic segmentation, not full 3D room reconstruction. Rugs, mirrors, reflections, stairs, very dark floors, furniture edges, and adjacent wall planes can need manual correction. It does not reveal floor underneath furniture. Try a clear, well-lit view of one surface at a time.

Tile repeats use perspective mapping and the actual swatch, with original light/shadow variation. Paint uses the selected colour with similar light variation. These are concept previews. Tile rows and columns are visual controls, not physical dimensions or quantity estimates. Confirm colours with physical samples and measure the room before purchase.

## Website and billing

The visualizer does not need a website AI endpoint or Vercel AI environment variables. Existing website login, registration and five-digit activation remain separate.

During setup, Vercel's hosted OpenAI route required payment-card verification. The unused test credential was revoked at zero recorded spend, its secret was removed from Vercel, and the hosted AI route was disabled. No credit purchase or subscription change was made. There is no paid-service fallback in the desktop visualizer.

## Model, licence and integrity

- Model: UperNet with ConvNeXt-Tiny, trained on ADE20K's 150 semantic classes. Floor is class 3 and wall is class 0 in its zero-based output.
- Original model: [openmmlab/upernet-convnext-tiny](https://huggingface.co/openmmlab/upernet-convnext-tiny).
- ONNX export: [JElvis/upernet-convnext-tiny-ade-onnx](https://huggingface.co/JElvis/upernet-convnext-tiny-ade-onnx), MIT licence, unmodified weights converted to ONNX.
- Pinned export revision: `a8e2807c3479bc617b37d8ed53e68660b3fa1ebb`.
- File size: `238434293` bytes.
- SHA-256: `fea729ab6c5d338bc79ad3d986b073e6faa12c97255eafd78a1f7145326e534e`.
- Runtime: [Microsoft ONNX Runtime](https://onnxruntime.ai/docs/get-started/with-csharp.html), CPU execution. Telemetry events are disabled by the app.
- The model licence and source notices are embedded in the app and copied into the model cache after download. A readable copy is in `docs/ROOM_AI_MODEL_LICENSE.txt` in the HisabERP repository.

Only the public model file is downloaded. The model host/CDN can see normal download metadata such as the computer's public IP address. Room photos, product textures and detection masks are not uploaded to an AI service. Only import customer photos you have permission to use.

## Troubleshooting

| Problem | Action |
| --- | --- |
| First model download fails | Check the internet connection and access to Hugging Face/CDN domains, then retry. No payment method is needed. |
| Download cancelled | Retry when ready; incomplete files are discarded. |
| Model integrity check fails | Retry the download. Do not bypass checksum verification. |
| Local model cannot run | Close other large applications and try the latest app build. On Windows, check the Visual C++ runtime prerequisite. |
| No clear surface detected | Try a better-lit photo showing more of the floor or wall. |
| AI misses floor or includes a rug | Correct the outline/object mask and add protected rectangles before exporting. |
| Tile photo repeats packaging/background | Import a flat, tightly cropped material swatch. |
| Wrong tile perspective | Adjust the four perspective corners and tile row/column controls. |

## Development and verification

- Desktop: `dotnet test tests/HisabPro.Core.Tests/HisabPro.Core.Tests.csproj --filter 'FullyQualifiedName~LocalRoomAiTests|FullyQualifiedName~RoomVisualizerTests'`.
- macOS packaging: `bash scripts/package-macos.sh --no-launch`.
- Standard releases: run `node scripts/build-release.mjs` after committing and pushing the source. It builds and verifies Windows x64 and Mac arm64 on native runners, collects the complete pair and cleans old generated files. See `docs/DESKTOP_RELEASES.md`. The native packaging scripts remain available for platform-specific debugging.
- Actual local inference was checked on a public room photograph on macOS: floor and wall were both detected and rendered, with zero changes outside their AI pixel masks. The photo and generated previews are temporary test assets and are not bundled with HisabERP. This single-photo check does not establish accuracy for every room.
