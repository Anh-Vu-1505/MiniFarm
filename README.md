# MiniFarm

MiniFarm là đồ án game mô phỏng nông trại 2D theo phong cách pixel art, phát triển bằng Unity và C#.

## Tính năng

- Trồng trọt, tưới nước, thu hoạch và chăm sóc cây ăn quả.
- Chăn nuôi, câu cá, khai hoang và mở rộng nông trại.
- Mua bán, quản lý kho, công cụ và năng lượng.
- Đào đường, lát đá, bố trí vật trang trí tự do.
- Chu kỳ ngày đêm, thời tiết, âm thanh và 5 ô lưu game.

## Cài đặt và chạy

1. Cài Unity Editor **6000.6.6f1** qua Unity Hub.
2. Clone repository hoặc tải mã nguồn dưới dạng ZIP và giải nén.
3. Trong Unity Hub, chọn **Add project from disk** và chọn thư mục chứa `Assets`, `Packages`, `ProjectSettings`.
4. Đợi Unity import và biên dịch. Mở `Assets/_MiniFarm/Scenes/MainMenu.unity`, sau đó nhấn Play.

Unity tự tạo các thư mục cache khi mở dự án; chúng không được lưu trong Git.

## Điều khiển

| Phím | Chức năng |
| --- | --- |
| WASD / phím mũi tên | Di chuyển |
| E | Tương tác |
| K | Chọn vật trang trí |
| H | Xem hướng dẫn |
| F11 | Menu trong game |

Các thao tác theo ngữ cảnh được hiển thị trực tiếp trong game.

## Cấu trúc dự án

```text
Assets/_MiniFarm/
├── Art/          # Hình ảnh, sprite và tài nguyên bản đồ
├── Editor/       # Công cụ biên tập, kiểm tra và build
├── Resources/    # Tài nguyên tải trong runtime
├── Scenes/       # MainMenu, MainFarm, FarmHouse
├── Scripts/      # Gameplay, chia theo chức năng
└── Tiles/        # Tile asset và palette
Packages/         # Unity dependencies
ProjectSettings/  # Cấu hình dự án
```

## Kiểm thử và build

Mở game trong Unity để kiểm tra menu, di chuyển, tương tác, trồng trọt, trang trí và lưu/tải game. Các công cụ kiểm tra đầu vào và build có trong menu **Tools > MiniFarm**. Kiểm tra Editor không thay thế kiểm thử gameplay hoặc bản build độc lập.

## Tài nguyên bên thứ ba

Xem [ASSET_NOTICE.md](ASSET_NOTICE.md) và các giấy phép/ghi công gốc đi kèm tài nguyên. Không mặc định toàn bộ tài nguyên có cùng giấy phép với mã nguồn.
