# LeFleur Island — E2EE Relay Server (`RelayDropTransport`)

Лёгкий self-hosted WebSocket-ретранслятор для работы **LFI Connect** и **LFI Drop** между ПК в разных сетях (без Radmin VPN и проброса портов).

- Весь трафик (статусы, чат, имена файлов и чанки) шифруется **AES-256-GCM (E2EE)** прямо на устройствах по коду комнаты.
- Сервер видит только хэш комнаты и зашифрованные пакеты — файлы и переписка на диск не пишутся.
- **Общий буфер обмена** через relay намеренно запрещён (работает только в прямой локальной сети LAN).

## Запуск через Docker

```bash
cd relay-server
docker build -t lfi-relay .
docker run -d --restart unless-stopped -p 29350:29350 --name lfi-relay lfi-relay
```

## Запуск через Python

```bash
pip install websockets
python relay-server/server.py --host 0.0.0.0 --port 29350
```

## Подключение в LeFleur Island

1. Открой **Настройки → LFI DROP · ЛОКАЛЬНАЯ СЕТЬ → Relay-сервер (интернет)**.
2. Включи переключатель **«Подключаться через Relay-сервер»**.
3. Укажи адрес (для продакшена рекомендуется TLS-прокси `wss://relay.example.com/ws`, для теста `ws://IP:29350/ws`).
4. Нажми **«Создать код»** и передай код комнаты другу — оба ПК появятся во вкладке **Connect** автоматически!
