Dawntoll — Linux x64 (glibc)

Архив содержит сервер с .NET runtime и сайт в каталоге wwwroot.
Распакуйте архив и откройте каталог dawntoll-linux-x64.

Для помощи в прямом соединении запустите:
   ./Dawntoll.Signal --Mode signal --urls http://127.0.0.1:8080

Откройте сайт сервера. Хост создаёт экипаж и передаёт одну ссылку гостям.
SignalR устанавливает связь, игровые данные идут напрямую. В этом режиме
coturn не требуется. Для игры через TURN выполните следующие шаги.

1. На Debian/Ubuntu установите coturn:
   sudo apt install coturn
   Если пакет запустил собственную службу coturn, на выделенном для игры VPS
   остановите её: sudo systemctl disable --now coturn
   Порт 3478 должен быть свободен для процесса, который запустит Dawntoll.

2. Распакуйте архив и запустите от обычного пользователя с правом записи
   в каталог приложения. Замените IP на публичный IPv4 сетевого интерфейса VPS:
   tar -xzf dawntoll-linux-x64.tar.gz
   cd dawntoll-linux-x64
   ./Dawntoll.Signal --Mode game --PublicIp 203.0.113.10

   Другой HTTP-порт задаётся обычным параметром ASP.NET Core, например:
   ./Dawntoll.Signal --Mode game --PublicIp 203.0.113.10 --urls http://127.0.0.1:9090
   Тогда в Nginx и в проверке curl используйте порт 9090.

   Первый запуск создаёт каталог state с секретом. Сохраните его при обновлении.
   Приложение обслуживает сайт и SignalR на http://127.0.0.1:8080.
   Проверка: curl -fsS http://127.0.0.1:8080/crews
   До создания экипажа ответ — [].

3. В Nginx проксируйте публичный HTTPS-домен игры на этот адрес.
   Внутри http:
     map $http_upgrade $dawntoll_connection { default upgrade; '' close; }

   Внутри существующего HTTPS server:
     location / {
         proxy_pass http://127.0.0.1:8080;
         proxy_http_version 1.1;
         proxy_set_header Host $host;
         proxy_set_header Upgrade $http_upgrade;
         proxy_set_header Connection $dawntoll_connection;
         proxy_read_timeout 1h;
     }

   Примените: sudo nginx -t && sudo systemctl reload nginx
   Откройте TCP 443 для Nginx, TCP/UDP 3478 и UDP 49160–49259 для TURN.
   Оба игрока открывают сайт по HTTPS. Один создаёт экипаж, второй нажимает
   «Присоединиться». Для остановки сервера в терминале нажмите Ctrl+C.

