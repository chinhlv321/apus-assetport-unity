# Changelog

## [1.8.0] - 2026-12-29

- Khi tắt *Build Addressables on Player Build*: đổi profile (env) hoặc app version không còn phải build lại content. Build player tự sửa URL catalog thay vì bị chặn. Vẫn chặn khi content thuộc CDN, project hoặc platform khác.
- **Build & Upload** có nút *Upload lại content đã build*: upload content đang có trong `ServerData/` làm baseline của app version hiện tại, không switch platform, không build.
- *Content Update* chạy được khi profile hoặc app version khác lúc build baseline. File `addressables_content_state.bin` không bị sửa.
- Build player bị chặn khi content build bằng Unity hoặc Addressables version khác (kể cả bản vá), hoặc không xác định được version (thiếu `apus-manifest.json`): phải build lại content.
- Build player và *Upload lại content đã build* bị chặn khi lần build content gần nhất là *Content Update* của app version khác: catalog của bản đó có thể trỏ tới bundle cũ không còn trong bản build. Version mới cần build Baseline.
- Cửa sổ **Build & Upload** đang mở tự đổi tên group mặc định khi app version đổi.
- Sửa lỗi: đổi app version trong Player Settings rồi build player ngay trong cùng phiên Editor thì package vẫn thấy version cũ (Addressables cache giá trị này), nên không chặn được APK trỏ nhầm catalog.
- CLI `BuildAndUpload` có thêm `-reupload`: upload content đang có trong `ServerData/<platform>/` làm baseline của app version hiện tại, không build.
- Sửa lỗi: **Remote Bundles** hiện và ping sai URL khi project vừa đổi Unity version mà chưa build lại content.
- `PlayerBuildGuard` đổi từ `IPreprocessBuildWithReport` sang `BuildPlayerProcessor`; bỏ `PlayerBuildGuard.Problem`, thay bằng `ContentReuse.Retarget`.

## [1.7.0] - 2026-11-26

- **Setup Addressables** có thêm tuỳ chọn: tắt *Build Addressables on Player Build* (không build lại content mỗi lần build player, ví dụ khi chỉ nâng version code), chọn group được sửa theo chuẩn, *Giữ nguyên* Content State Build Path và Check for Update Issues. Cửa sổ mở lên lấy giá trị hiện tại của project và nhớ lựa chọn, nên Apply lại không ghi đè phần đã custom.
- Khi tắt *Build Addressables on Player Build*: build player bị chặn nếu content đã build trỏ tới catalog của profile (env) hoặc app version khác, kèm hướng dẫn build lại content.
- **Build & Upload** có ô **Profile**. CLI có `-profile dev|staging|prod`.
- `ApusHooks`: `BeforeBuild` (throw để hủy), `AfterBuild`, `AfterUpload`, `AfterGroupCompleted` cho code của project. `ReleaseUploadResult` có thêm `GroupId`.
- **Check Addressables Config**: mỗi cảnh báo có ID (in trong `[ ]`); bỏ qua cảnh báo theo ID ở Project Settings > Apus Asset Port. Lỗi không bỏ qua được. *Build Addressables on Player Build* tắt không còn bị cảnh báo.
- `AddressablesSetup.Options` thêm `DoNotBuildWithPlayer`, `SkipGroups`, `KeepContentStatePath`, `KeepUpdateRestrictions` (mặc định giữ hành vi cũ).

## [1.6.0] - 2026-11-23

- Upload thử lại khi R2 trả `400 BadDigest` (body hỏng trên đường truyền), giống trang web.
- Build & Upload giữ không cho Editor reload assembly trong lúc đang upload (sửa script giữa chừng không còn làm upload chạy lại).
- Cửa sổ **Apus > Remote Config…**: xem remote config của dev / staging / prod và sửa rồi publish dev / staging ngay trong Editor (prod chỉ xem, publish prod trên portal). Cần portal bản mới: service token được đọc remote config và publish dev / staging.
- Thêm EditMode test cho `Json` và `ManifestValidator` (cùng ca với `worker/test/shared.test.ts` của portal).

## [1.5.0] - 2026-11-05

- `Remote.LoadPath` mới: `<cdn>/bundles/<project>/[BuildTarget]/[UnityEngine.Application.unityVersion]`. Addressables giữ nguyên tên bundle (hash) khi build lại cùng nội dung bằng Unity version khác, nhưng nội dung file khác, nên portal chặn upload ("same name but different content"). Mỗi Unity version giờ có thư mục bundle riêng trên CDN.
- `apus-manifest.json` có thêm `bundleSubdir` (= `unityVersion`) khi `Remote.LoadPath` của profile đang chọn kết thúc bằng Unity version; portal lưu bundle vào `bundles/<project>/<platform>/<unityVersion>/`.
- Cần portal có migration 0006 (deploy portal trước). Project cũ: chạy lại **Apus > Setup Addressables…** để lấy LoadPath mới, rồi build **baseline** mới (bản update phải cùng thư mục với baseline của nó).

## [1.4.0] - 2026-11-03

- Asset **Remote Config Defaults** (Assets > Create > Apus): khai báo key / kiểu / giá trị mặc định của remote config trong project. `new ApusRemoteConfig(url, defaults)` dùng nó làm fallback cho key chưa publish.
- Menu **Apus > Export Remote Config Defaults…** (và *Export JSON…* trên asset): ghi file `[{"key","type","value"}]` để Import trên trang Remote config của portal. Key sai hoặc trùng thì không export.

## [1.3.0] - 2026-11-02

- Thêm assembly runtime `Apus.AssetPort` với `ApusRemoteConfig`: tải remote config publish từ trang **Remote config** của portal (file JSON trên CDN, không cần build/upload Addressables), cache giá trị lần trước (WebGL: `PlayerPrefs`), getter có fallback. File chỉ được nhận khi `publishedAt` mới hơn bản đang dùng (bỏ qua edge CDN cũ, vẫn nhận khi DB portal dựng lại). Cần portal đã có migration 0005.
- `Json` chuyển sang assembly runtime (Editor dùng qua `InternalsVisibleTo`), thêm giới hạn lồng 64 tầng (lỗi `FormatException` thay vì tràn stack).
- Menu **Apus > Open ServerData Folder**: mở thư mục build remote (`ServerData/[BuildTarget]` của profile đang chọn) trong Explorer/Finder.
- Menu **Apus > Remote Bundles…**: liệt kê bundle của build gần nhất theo group (đọc `apus-manifest.json`), *Ping CDN* gửi HEAD tới `Remote.LoadPath` để xem file nào đã có trên CDN và đúng dung lượng; bấm tên file để copy URL.

## [1.2.2] - 2026-10-30

- Build & Upload: group nháp hết hạn hoặc bị xoá (404) thì hướng dẫn bấm "Đóng / build mới" thay vì để Thử lại mãi.
- Setup Addressables: cảnh báo khi đổi Content State Build Path tuỳ chỉnh về mặc định (cần chuyển `addressables_content_state.bin`).

## [1.2.1] - 2026-10-30

- Dọn file cũ chỉ khi thư mục remote tên đúng `[BuildTarget]`. Trước đây thư mục khác cũng bị dọn từ lần build thứ hai (vì manifest đã được ghi ở lần đầu), có thể xoá file không liên quan.
- Build & Upload: nút **Thử lại** khi job lỗi, tiếp tục cùng group và không build lại platform đã upload xong.
- Upload: bundle trùng tên khác MD5 trên storage dừng ngay và báo tên file, không upload lại vô ích.
- Dev local chỉ nhận đúng `localhost`, `127.0.0.1`, `[::1]` (khớp portal); bỏ `*.localhost`.

## [1.2.0] - 2026-10-30

- Hỗ trợ platform **WebGL**: manifest nhận `WebGL`, cửa sổ Build & Upload có thêm ô chọn WebGL (cần portal đã có migration 0004).

## [1.1.0] - 2026-10-20

- Thêm **Apus > Setup Addressables…**: dán JSON "Cấu hình nhanh" từ trang Settings của portal (hoặc nhập tay) → tạo/cập nhật 3 profile `dev`/`staging`/`prod` (`Remote.BuildPath`, `Remote.LoadPath`, `Apus.CatalogLoadPath`), cấu hình remote catalog, Player Version Override `content`, Build with Player, Fail Build, Content State Build Path; tuỳ chọn sửa group theo chuẩn và bật *Only update catalogs manually*. API cho script/CI: `AddressablesSetup.Apply(PortalSetupConfig, Options)`.
- Project Settings lưu thêm CDN base URL và envPath dev/staging (đầu vào của Setup Addressables).
- Manifest: tên file cho phép chữ Unicode (khớp portal mới).
- Upload: xin presigned URL theo từng đợt ngay trước khi upload đợt đó; URL cũ hơn 45 phút hoặc bị R2 trả 403 thì xin lại (tối đa 2 lần mỗi file).
- Upload: HTTP 412 (file đã có trên storage, header `If-None-Match: *`) không còn là lỗi; bước verify quyết định khớp hay sai MD5.
- Upload: một file lỗi thì huỷ các file đang upload song song; kiểm tra tên file portal trả về khớp với manifest.
- Upload: các API idempotent (tạo group theo `groupKey`, tạo release, presign, verify, chốt group) được thử lại khi lỗi mạng/5xx/408/429; không thử lại 3xx/4xx.
- Upload: URL presigned tuyệt đối được dùng nguyên văn (không ghép với Portal URL); luôn gửi `Content-Length`.
- Timeout HTTP được báo là timeout, không còn bị hiểu là người dùng huỷ. Huỷ job không dispose HttpClient khi request còn chạy.
- Build: lỗi trong *Check Addressables Config* chặn build (cửa sổ, CLI và `BuildRunner`); cảnh báo vẫn cho tiếp tục.
- Build: bundle của group remote nằm ngoài thư mục remote catalog là lỗi (trước đây bị bỏ khỏi manifest).
- Build: Build Remote Catalog tắt là lỗi khi chạy Build & Upload / CLI.
- Dọn file cũ chỉ khi thư mục tên đúng `[BuildTarget]` hoặc đã có `apus-manifest.json`, và chỉ sau khi manifest hợp lệ.
- Nếu thư mục có cả `catalog_content.json` và `.bin`, chỉ lấy file đúng định dạng catalog hiện tại.
- `gitCommit` có hậu tố `-dirty` khi working tree có thay đổi chưa commit.
- Credentials trong EditorPrefs tách theo Portal URL **và** project slug (tự đọc key cũ của 1.0.0 một lần rồi ghi sang key mới).
- CLI: `-groupKey`, `-kind`… thiếu giá trị (hoặc theo sau là flag khác) là lỗi.
- JSON parser chặt hơn (chỉ whitespace JSON, `\u` đúng 4 hex, số đúng cú pháp); `GetLong` từ chối số không nguyên.
- Log của job giữ tối đa 2000 dòng; ngày giờ định dạng InvariantCulture.

## [1.0.0]

- `apus-manifest.json` (schema 1) được ghi sau mỗi lần build Addressables có remote catalog. Các file cũ trong thư mục remote bị xoá.
- Thêm Project Settings *Apus Asset Port*; credentials lưu trong EditorPrefs hoặc lấy từ biến môi trường.
- Thêm menu *Apus > Check Addressables Config* để kiểm tra cấu hình Addressables theo mục "Cấu hình Addressables" trong README.
- Thêm *Apus > Build & Upload…*: build nhiều platform rồi upload vào một group nháp, tiếp tục được sau domain reload.
- CLI: `Apus.AssetPort.Cli.BuildAndUpload`, `Apus.AssetPort.Cli.WriteManifestOnly`.
- Hỗ trợ Addressables 1.21.x và 2.x.
