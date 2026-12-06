import asyncio
import websockets

# Хранилище всех подключённых клиентов
connected_clients = set()

async def handler(websocket):
    # Добавляем клиента в список
    connected_clients.add(websocket)
    try:
        async for message in websocket:
            # Пересылаем сообщение всем остальным клиентам
            for client in connected_clients:
                if client != websocket:
                    try:
                        await client.send(message)
                    except Exception:
                        # Если у кого-то отвалилось соединение, игнорируем
                        pass
    except websockets.exceptions.ConnectionClosed:
        pass
    finally:
        # Удаляем клиента при отключении
        connected_clients.discard(websocket)

async def main():
    # 0.0.0.0 — критически важно! Слушаем все сетевые интерфейсы
    async with websockets.serve(handler, "0.0.0.0", 8765):
        await asyncio.Future()  # Запускаем навсегда

if __name__ == "__main__":
    asyncio.run(main())
