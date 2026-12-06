# Triển khai Instory trên AWS

Bản triển khai dùng tài khoản `092201262875`, region `ap-southeast-1` (Singapore).
CloudFormation stack: `instory`. Mẫu hạ tầng: `deploy/aws.yml`.

## Dịch vụ

| Thành phần | Tài nguyên | Thiết lập |
|---|---|---|
| Website HTTPS | https://d3bxzivb46uej3.cloudfront.net | Tạo CloudFront distribution |
| Media HTTPS | S3 regional HTTPS | API dùng bucket trong `RuntimeMediaBucketName` |
| EC2 có sẵn | `i-0b3a2deb9e5aab2b9`, `t3a.micro`, Ubuntu, 20 GB gp3, Docker + Nginx + SSM | Tái sử dụng EC2 và ổ đĩa |
| Origin CloudFront | Public DNS của EC2 | Tham số `OriginDomainName` |
| RDS | `instory`, PostgreSQL 17.11, `db.t4g.micro`, backup 7 ngày | Tái sử dụng database |
| ECR có sẵn | `092201262875.dkr.ecr.ap-southeast-1.amazonaws.com/instory/backend` | Tái sử dụng backend repository; image theo commit SHA |
| Media bucket có sẵn | `instory-media-092201262875-ap-southeast-1` | API dùng instance role, bucket cho phép đọc HTTPS các prefix media được cấp quyền |
| Artifact bucket | `instory-artifacts-zblrc3x7bwly`, private, releases hết hạn sau 30 ngày | Tạo mới |
| Cấu hình runtime | Secrets Manager `instory/production` | Tái sử dụng secret; cập nhật cấu hình production |
| Instance role | `Instory`: đọc secret, ECR, artifacts; đọc/ghi media; SSM | Tái sử dụng; thu hẹp quyền và bật SSM |
| CI role | `instory-github-deploy`: GitHub OIDC, chỉ `qbael/Instory` nhánh `main` | Tạo role và GitHub OIDC provider |

CloudFront chuyển website/API/SignalR cùng origin đến Nginx. Nginx phục vụ SPA,
proxy `/api/`, `/hubs/` (WebSocket), `/health` đến API tại `127.0.0.1:8080`.
Production đang trả URL S3 HTTPS trực tiếp cho media. Distribution media cũ
trỏ đến bucket đã bị gỡ. Quyền đọc gói release thuộc artifact bucket riêng.
Security group chỉ cho CloudFront vào cổng 80. RDS cho phép EC2 vào cổng 5432 và
CIDR được chỉ định trong `LocalDatabaseCidr` nếu đã cấu hình truy cập từ máy cá nhân.
Quản trị máy bằng SSM, không mở SSH hoặc cổng API ra Internet.

IPv4 tự động của EC2 có thể đổi sau khi stop/start. Khi đó cập nhật
`OriginDomainName` bằng public DNS mới của EC2 trong CloudFormation.

`instory.codes` không phân giải DNS khi thiết lập. URL CloudFront hoạt động độc lập
với domain này; gắn domain riêng cần DNS + ACM và cập nhật Google OAuth origins.
Database cũ không còn instance/snapshot, nên đây là database mới. S3 cũ được giữ lại.
Stack cũng tạo database subnet group và hai security group cho EC2/RDS; VPC/subnet
có sẵn được tái sử dụng.

## CI/CD

`.github/workflows/ci-cd.yml` kiểm tra pull request và `main`:

- Backend: restore, Release build, tests, coverage.
- Frontend: `npm ci`, lint, test, production build.
- Triển khai: kiểm tra secrets rendering, deploy thành công và rollback khi lỗi.

Push/merge vào `main`, hoặc chạy workflow thủ công trên `main`, sẽ:

1. Nhận AWS credentials tạm thời bằng OIDC.
2. Build/push image ECR với tag commit SHA; tag immutable được tái sử dụng khi chạy lại.
3. Gói `frontend/` và `deploy/`, tải lên S3.
4. Gọi SSM để EC2 tải release, đọc Secrets Manager, chạy Docker Compose.
5. Chờ database/API health, đổi symlink frontend, kiểm tra URL public và commit marker.
6. Khôi phục backend/frontend/Nginx của release trước nếu deploy lỗi.

Role `instory-github-deploy` cần `ecr:BatchGetImage` trên `instory/backend` để
Docker xác minh manifest khi push. Với stack đã tạo, cập nhật `deploy/aws.yml`
trên CloudFormation trước khi chạy lại pipeline.

Một EC2 chạy một API instance; mỗi restart có gián đoạn ngắn.
Deploy không tự hoàn nguyên database migration. Migration tiếp theo cần tương thích
với release trước hoặc có kế hoạch phục hồi RDS; bản khởi tạo này tạo schema mới.

CloudFormation và GitHub Actions triển khai ở `ap-southeast-1`. Role deploy
từ chối request AWS gửi tới region khác. Workflow lấy địa chỉ registry khi
đăng nhập ECR ở Singapore.

GitHub Actions **variables** (không chứa mật khẩu): `ECR_REPOSITORY`,
`INSTANCE_ID`, `ARTIFACT_BUCKET`, `AWS_DEPLOY_ROLE_ARN`,
`SITE_URL`, `VITE_GOOGLE_CLIENT_ID`. Không cần AWS access key hoặc SSH key trong GitHub.

Đặt repository variable `DEPLOY_ENABLED=false` để tạm dừng bước deploy trong khi
CI vẫn chạy. Đặt `DEPLOY_ENABLED=true` khi hạ tầng sẵn sàng nhận bản phát hành.

## Tên miền riêng

GitHub Student Developer Pack miễn phí năm đầu cho `.me` qua Namecheap, `.tech`
tiêu chuẩn qua get.tech và một số đuôi như `.dev` qua Name.com. Kiểm tra điều kiện
và giá gia hạn tại [GitHub Education](https://education.github.com/pack?tag=Domains)
và nhà đăng ký. Nếu còn quyền quản lý `instory.codes`, có thể dùng lại domain này.

Để dùng DNS có sẵn của nhà đăng ký, chọn một subdomain như `www.instory.codes`.
Yêu cầu chứng chỉ ACM tại `us-east-1`, xác thực bằng DNS và gắn chứng chỉ cùng
subdomain vào website CloudFront. Tạo CNAME từ `www` đến hostname CloudFront của
website. Route 53 không cần thiết cho cấu hình này. Sau khi HTTPS hoạt động, cập
nhật `SITE_URL`, `Cors__AllowedOrigins` và Authorized JavaScript origins trong
Google OAuth. Xem [hướng dẫn CloudFront](https://docs.aws.amazon.com/AmazonCloudFront/latest/DeveloperGuide/cnames-and-https-procedures.html).

## Secrets và Google

Secret nhận JSON phẳng (dấu `__`) hoặc lồng nhau; `render-secrets.py` chuyển thành
Compose JSON override mode `0600`. Secrets không nằm trong image hoặc frontend.
Các khóa runtime:

- `ConnectionStrings__Instory`: RDS endpoint, database `Instory`, username/password,
  `SSL Mode=VerifyFull;Root Certificate=/app/rds-ca-bundle.pem`.
- `JwtSettings__SecretKey`, `Issuer`, `Audience`, `ExpirationMinutes`,
  `RefreshTokenExpirationDays`.
- `AWS__Region`, `AWS__BucketName`, `AWS__PublicBaseUrl` (để trống khi dùng URL S3 HTTPS).
- `Google__ClientId`: trùng `VITE_GOOGLE_CLIENT_ID` lúc build frontend.
- `Email__Host`, `Port`, `Username`, `Password`, `FromName`; `FromEmail` nếu khác username.
- `Cors__AllowedOrigins__0`: website HTTPS origin.

OAuth project: `instory-499507`, client Instory
`340684800952-gt4r2o1a5oh9fj8mpfv3sk36jq0orjiq.apps.googleusercontent.com`.
Authorized JavaScript origins cần website HTTPS ở trên. Login dùng Google ID-token
popup, không cần OAuth client secret hoặc callback backend. Google có thể mất vài
phút để áp dụng thay đổi. Đăng nhập Google và đăng ký bằng OTP qua email thật
đã được xác minh trên website AWS; tài khoản chủ sở hữu đã có quyền Admin.

## Dịch vụ ngoài AWS

| Dịch vụ | Cấu hình | Thiết lập |
|---|---|---|
| GitHub Actions | CI/CD trong `qbael/Instory`, 8 repository variables, AWS OIDC | Tạo workflow và variables; dùng repository có sẵn |
| Google Cloud OAuth | Project `instory-499507`, client Instory, website CloudFront trong Authorized JavaScript origins | Cập nhật client có sẵn; không tạo project/client mới |
| Gmail SMTP | Gửi OTP qua `smtp.gmail.com:587`, thông tin đăng nhập ở Secrets Manager | Tái sử dụng tài khoản SMTP có sẵn; không tạo mailbox mới |

## Vận hành và kiểm tra

### Gọi thoại WebRTC

Instory dùng SignalR tại `/hubs/calls` qua WSS để trao đổi tín hiệu. Frontend
nhận danh sách ICE server và thông tin đăng nhập TURN có hạn hai giờ từ backend
sau khi đăng nhập. Âm thanh đi giữa các trình duyệt hoặc qua TURN. Cấu hình
proxy `/hubs/` hiện có đã bao phủ CallHub.

Để gọi giữa các mạng, cấu hình Coturn với DNS riêng và chứng chỉ hợp lệ. Cho phép
TCP/UDP vào cổng TURN 3478, TCP 5349 nếu dùng TURN qua TLS, và dải cổng UDP relay
đã cấu hình bằng `min-port`/`max-port`. Nếu Coturn ở sau NAT, cấu hình
`external-ip` và ánh xạ cùng dải cổng relay ra địa chỉ công khai. Bật
`use-auth-secret` và đặt `static-auth-secret` bằng một secret ngẫu nhiên dành
riêng cho TURN. Cấu hình cổng, TLS và giới hạn cấp phát theo hạ tầng. Xem
[tài liệu cấu hình Coturn](https://github.com/coturn/coturn/blob/master/README.turnserver).

Thêm các trường sau vào Secrets Manager `instory/production` và triển khai lại API
để đọc cấu hình runtime. Dùng cùng giá trị secret ở backend và Coturn.

```json
{
  "AudioCalls": {
    "VideoEnabled": false,
    "StunUrls": ["stun:turn.example.com:3478"],
    "TurnUrls": [
      "turn:turn.example.com:3478?transport=udp",
      "turn:turn.example.com:3478?transport=tcp",
      "turns:turn.example.com:5349?transport=tcp"
    ],
    "TurnSharedSecret": "<cùng secret với Coturn>"
  }
}
```

Chỉ giữ URL tương ứng với listener đã mở. Không đặt `TurnSharedSecret` trong
`VITE_*`, Git hoặc log. Có thể dùng các biến môi trường .NET tương ứng khi chạy local,
chẳng hạn `AudioCalls__TurnUrls__0` và `AudioCalls__TurnSharedSecret`. Khi không cấu
hình TURN, vẫn có thể thử WebRTC trực tiếp trên localhost. Truy cập từ thiết bị khác
cần HTTPS để trình duyệt cấp quyền micro.

`AudioCalls__VideoEnabled` điều khiển cả API và nút gọi video. Mặc định bật trong
Development và tắt trong Production. Triển khai backend và frontend cùng release,
kiểm tra video qua TURN trên staging rồi mới bật production.

Nghiệm thu bằng tài khoản thử nghiệm trên hai mạng khác nhau, ví dụ Wi-Fi và mạng
di động. Kiểm tra âm thanh hai chiều, rồi xem cặp ICE được chọn trong
`chrome://webrtc-internals`. Để xác nhận TURN, dùng chế độ ICE `relay` trong bài thử
và kiểm tra cặp đang truyền audio có candidate loại `relay` và bộ đếm byte tăng ở
cả hai đầu. Gọi được thôi chưa chứng minh rằng TURN đang hoạt động.

- **25–26** Thử gọi/nhận 1–1, từ chối, hủy, bật/tắt micro và kết thúc từ mỗi phía.
  Xác nhận audio track dừng sau khi kết thúc.
- **27–28** Thử ba người gọi nhóm. Một người rời rồi vào lại trong khi kết nối
  của hai người còn lại tiếp tục truyền âm thanh.
- **29** Dùng tài khoản ngoài nhóm để kiểm tra quyền. Thử từ chối micro, mất mạng
  ngắn rồi hồi phục và đóng tab. Xác nhận người đã ngắt kết nối bị gỡ sau thời gian
  chờ 20 giây và nhóm còn lại vẫn gọi được. Thử thêm mất kết nối media khi signaling
  vẫn hoạt động. Trình duyệt thử khôi phục ICE trong tối đa 15 giây.

Phiên gọi nằm trong bộ nhớ của một API instance. Triển khai lại hoặc khởi động lại
API sẽ kết thúc các cuộc gọi đang hoạt động.

### Kiểm tra hạ tầng

```bash
aws login
aws cloudformation describe-stacks --stack-name instory --region ap-southeast-1
aws ssm start-session --target i-0b3a2deb9e5aab2b9 --region ap-southeast-1
```

Trong EC2, release tại `/opt/instory/current`, release trước tại `/opt/instory/previous`.
Docker volume `instory_dataprotection_keys` được giữ qua deploy. Logs container xoay
vòng 3 file x 10MB; Nginx log bỏ query để không ghi SignalR access token.

```bash
curl --fail https://d3bxzivb46uej3.cloudfront.net/health
curl --fail https://d3bxzivb46uej3.cloudfront.net/release.txt
python3 deploy/test_deploy.py
python3 deploy/smoke.py --self-test
node deploy/realtime-smoke.mjs --self-test
```

Live smoke chỉ dùng hai tài khoản `@example.invalid` có username `instory_smoke_*`.
Đặt `SITE_URL`, `SMOKE_EMAIL`, `SMOKE_PASSWORD`, `SECOND_EMAIL`, `SECOND_PASSWORD`;
chạy `smoke.py --register-only`, xác nhận email trong DB và cấp Admin cho tài khoản
thứ nhất, rồi chạy `smoke.py` và `realtime-smoke.mjs`. Script không gửi OTP và xuất
`CLEANUP_MANIFEST` cho các bản ghi/media cần dọn. Không dùng tài khoản thật cho smoke.
Admin thật được cấp cho tài khoản chủ sở hữu sau khi đăng ký/xác minh hoặc Google login.
Bộ kiểm tra live bao gồm đăng nhập/refresh cookie, profile, kết bạn, CRUD bài viết,
media, tìm kiếm/hashtag, story/highlight, chat, thông báo, báo cáo và quản trị.
`realtime-smoke.mjs` kiểm tra WSS và đúng sự kiện tin nhắn, bài mới, lượt thích,
bình luận. Google/OTP được kiểm tra bằng tài khoản thật, riêng với các tài khoản synthetic.

CloudFormation giữ artifact bucket khi xóa stack, tạo snapshot RDS, và bật RDS deletion
protection. Khi cập nhật stack, dùng `UsePreviousValue` cho `DatabasePassword` để
không ghi mật khẩu vào command line. EC2/ECR/media bucket/secret có sẵn được tái sử dụng,
không thuộc vòng đời tạo/xóa của stack. Instance security group và managed SSM policy
đã cấu hình ngoài stack; giữ chúng khi phục hồi cấu hình EC2.
