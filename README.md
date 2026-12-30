# Hệ thống giám sát cảm biến IoT

| Thông tin    | Nội dung                                                      |
| ------------ | ------------------------------------------------------------- |
| Sản phẩm     | Hệ thống giám sát cảm biến IoT (Đề tài 06)                    |
| Học phần     | Phát triển ứng dụng phân tán                                  |
| Họ và tên    | Phí Đức Phi                                                   |
| Mã sinh viên | DTC241200011                                                  |
| Mã nguồn     | https://github.com/DTC241200011/DTC241200011_SensorMonitoring |

## 1. Giới thiệu

Hệ thống tiếp nhận dữ liệu từ nhiều cảm biến giả lập, lưu trữ dữ liệu, cho phép tra cứu trạng thái gần nhất và lịch sử đo. Khi giá trị đo vượt ngưỡng cấu hình của cảm biến, hệ thống phát sự kiện cảnh báo và đẩy đến client giám sát theo thời gian thực.

## 2. Kiến trúc

```
Sensor Simulator --HTTP--> Sensor API --publish--> RabbitMQ (queue sensor.readings)
                                                        |
                                                        v
                                                 Monitor Worker --> PostgreSQL
                                                        |
                                    publish (exchange sensor.alerts, fanout)
                                                        |
                                                        v
                                   Notification Service (queue notification.alerts)
                                                        |
                                                   SignalR hub
                                                        v
                                                 Dashboard Client
```

| Thành phần           | Vai trò                                                                                                             |
| -------------------- | ------------------------------------------------------------------------------------------------------------------- |
| Sensor Simulator     | Console App giả lập nhiều cảm biến, tự đăng ký và gửi dữ liệu đo định kỳ                                            |
| Sensor API           | Minimal API: đăng ký cảm biến, nhận dữ liệu đo, tra cứu dữ liệu. Không ghi dữ liệu đo trực tiếp mà đưa vào hàng đợi |
| RabbitMQ             | Hàng đợi `sensor.readings` (bền vững) và exchange `sensor.alerts` (fanout)                                          |
| Monitor Worker       | Lấy dữ liệu đo từ hàng đợi, lưu vào PostgreSQL, so sánh với ngưỡng, phát sự kiện cảnh báo                           |
| PostgreSQL           | Lưu bảng `Sensors` và `Readings`                                                                                    |
| Notification Service | Nhận sự kiện cảnh báo từ RabbitMQ và đẩy realtime qua SignalR (`/hubs/alerts`)                                      |
| Dashboard Client     | Console App nhận và hiển thị cảnh báo realtime                                                                      |

### Cơ chế giao tiếp phân tán

- **HTTP/REST**: Simulator và client gọi Sensor API.
- **Message queue (RabbitMQ)**: tách việc nhận dữ liệu khỏi việc xử lý. Dữ liệu đo không mất khi Worker tạm dừng vì queue và message đều được lưu bền vững.
- **Publish/Subscribe**: Worker phát sự kiện vượt ngưỡng lên exchange dạng fanout, các bên quan tâm tự gắn queue riêng để nhận.
- **SignalR (WebSocket)**: đẩy cảnh báo realtime từ Notification Service đến client, client tự kết nối lại khi mất kết nối.

## 3. Công nghệ

- C#, .NET 10, ASP.NET Core Minimal API, Worker Service
- RabbitMQ (thư viện `RabbitMQ.Client`)
- SignalR
- PostgreSQL, Entity Framework Core (`Npgsql.EntityFrameworkCore.PostgreSQL`)
- Docker, Docker Compose, Git

## 4. Cấu trúc thư mục

```
SensorMonitoring/
├── docker-compose.yml
├── .env.example
├── .dockerignore
├── SensorMonitoring.slnx
└── src/
    ├── Shared.Contracts/        # message, request DTO, tên queue/exchange dùng chung
    ├── Shared.Data/             # entity Sensor, Reading và SensorDbContext
    ├── SensorApi/               # + Dockerfile
    ├── MonitorWorker/           # + Dockerfile
    ├── NotificationService/     # + Dockerfile
    ├── DashboardClient/         # + Dockerfile
    └── SensorSimulator/         # + Dockerfile
```

## 5. Yêu cầu cài đặt

- Docker Desktop (có Docker Compose)
- Git
- .NET 10 SDK (chỉ cần khi chạy từng thành phần ngoài Docker)

## 6. Chạy toàn bộ hệ thống bằng Docker Compose

```powershell
git clone https://github.com/DTC241200011/DTC241200011_SensorMonitoring.git
cd DTC241200011_SensorMonitoring
Copy-Item .env.example .env
docker compose up --build -d
docker compose ps
```

Các cổng sử dụng trên máy:

| Thành phần           | Địa chỉ                                                               |
| -------------------- | --------------------------------------------------------------------- |
| Sensor API           | http://localhost:5000 (`/health`)                                     |
| Notification Service | http://localhost:5100 (`/health`)                                     |
| RabbitMQ Management  | http://localhost:15672 (tài khoản trong `.env`, mặc định guest/guest) |
| PostgreSQL           | localhost:5432                                                        |

Xem log luồng xử lý:

```powershell
docker compose logs -f sensor-simulator monitor-worker notification-service dashboard-client
```

Dashboard Client in dòng `CANH BAO: ...` khi Simulator gửi giá trị vượt ngưỡng.

Dừng hệ thống: `docker compose down` (dữ liệu PostgreSQL vẫn giữ trong volume `pgdata`; thêm `-v` để xóa dữ liệu).

## 7. Chạy từng thành phần trên máy (phát triển)

Chỉ chạy RabbitMQ và PostgreSQL bằng Docker, các thành phần còn lại chạy bằng `dotnet`. Mỗi lệnh dưới đây chạy ở một cửa sổ PowerShell riêng, theo thứ tự:

```powershell
docker compose up -d rabbitmq postgres
dotnet build

dotnet run --project src/SensorApi --no-build --urls http://localhost:5000
dotnet run --project src/MonitorWorker --no-build
dotnet run --project src/NotificationService --no-build --urls http://localhost:5100
dotnet run --project src/DashboardClient --no-build
dotnet run --project src/SensorSimulator --no-build
```

Trước khi build lại, cần dừng các chương trình đang chạy, nếu không Windows sẽ khóa các file `.dll`.

## 8. API

| Phương thức | Đường dẫn                       | Mô tả                                                                        |
| ----------- | ------------------------------- | ---------------------------------------------------------------------------- |
| POST        | `/sensors`                      | Đăng ký cảm biến (`name`, `type`, `threshold`)                               |
| GET         | `/sensors`                      | Danh sách cảm biến                                                           |
| POST        | `/sensors/{id}/readings`        | Gửi dữ liệu đo (`value`, `timestamp` tùy chọn), đưa vào hàng đợi, trả về 202 |
| GET         | `/sensors/{id}/readings/latest` | Dữ liệu đo mới nhất của cảm biến                                             |
| GET         | `/sensors/{id}/readings`        | Lịch sử dữ liệu đo, hỗ trợ `from`, `to`, `limit` (mặc định 100, tối đa 1000) |
| GET         | `/health`                       | Kiểm tra dịch vụ                                                             |

Mỗi bản ghi đo gồm cảm biến, thời điểm đo, giá trị đo, ngưỡng cảnh báo (lấy từ cảm biến) và trạng thái cảnh báo (`isAlert`).

Ví dụ:

```powershell
$sensor = Invoke-RestMethod -Method Post -Uri http://localhost:5000/sensors -ContentType "application/json" -Body '{"name":"Phong server","type":"temperature","threshold":35}'
$id = $sensor.id
Invoke-RestMethod -Method Post -Uri "http://localhost:5000/sensors/$id/readings" -ContentType "application/json" -Body '{"value":42}'
Invoke-RestMethod "http://localhost:5000/sensors/$id/readings/latest"
Invoke-RestMethod "http://localhost:5000/sensors/$id/readings?from=2026-12-20T00:00:00Z&to=2026-12-31T00:00:00Z&limit=50"
```

Thời gian trên đường dẫn dùng đuôi `Z` (UTC).

## 9. Cấu hình

Các cấu hình phụ thuộc môi trường (connection string, địa chỉ RabbitMQ, URL service, cổng) không ghi cứng trong mã nguồn mà truyền qua biến môi trường trong `docker-compose.yml` và file `.env`.

| Biến                                                                                                   | Ý nghĩa                                  |
| ------------------------------------------------------------------------------------------------------ | ---------------------------------------- |
| `RABBITMQ_USER`, `RABBITMQ_PASS`                                                                       | Tài khoản RabbitMQ                       |
| `POSTGRES_USER`, `POSTGRES_PASSWORD`, `POSTGRES_DB`                                                    | Thông tin PostgreSQL                     |
| `RabbitMQ__Host`, `RabbitMQ__Port`, `RabbitMQ__User`, `RabbitMQ__Password`                             | Cấu hình RabbitMQ của từng service       |
| `ConnectionStrings__Default`                                                                           | Chuỗi kết nối PostgreSQL                 |
| `Notification__HubUrl`                                                                                 | Địa chỉ SignalR hub của Dashboard Client |
| `SensorApi__BaseUrl`, `Simulator__SensorCount`, `Simulator__IntervalSeconds`, `Simulator__AlertChance` | Cấu hình Sensor Simulator                |

Các container giao tiếp với nhau qua mạng `sensor-net` bằng tên service (`rabbitmq`, `postgres`, `sensor-api`, `notification-service`).

## 10. Kiểm tra khả năng phục hồi

1. Dừng Worker: `docker compose stop monitor-worker`. Simulator vẫn gửi dữ liệu, queue `sensor.readings` trên RabbitMQ tăng dần (cột Ready tại http://localhost:15672), dữ liệu không mất.
2. Chạy lại Worker: `docker compose start monitor-worker`. Worker nhận hết dữ liệu tồn đọng và lưu vào database.
3. Dừng Notification Service: `docker compose stop notification-service`. Dashboard Client báo mất kết nối và tự kết nối lại khi service chạy lại. Cảnh báo phát trong thời gian đó nằm trong queue `notification.alerts` và được gửi khi service hoạt động trở lại.
4. Dừng Sensor API: Simulator ghi log lỗi và tự gửi tiếp khi API chạy lại.

Các service chờ RabbitMQ và PostgreSQL sẵn sàng bằng cơ chế thử lại khi khởi động.

## 11. Logging

Mỗi service ghi log theo từng bước xử lý (Sensor API nhận dữ liệu, Worker lưu và kiểm tra ngưỡng, Notification Service đẩy cảnh báo, Dashboard Client nhận cảnh báo), kèm mã `ReadingId` và tên cảm biến để theo dõi một bản ghi đi qua cả hệ thống.
