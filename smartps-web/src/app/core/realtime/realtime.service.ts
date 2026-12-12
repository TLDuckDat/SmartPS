import { Injectable, signal } from '@angular/core';
import {
  HubConnection,
  HubConnectionBuilder,
  HubConnectionState,
  LogLevel,
} from '@microsoft/signalr';

/**
 * Kết nối SignalR tới /hubs/operations cho khu quản trị:
 * nhận tín hiệu biến động bãi xe (từ Desktop/Web) và đơn đăng ký mới để tự động tải lại dữ liệu.
 */
@Injectable({ providedIn: 'root' })
export class RealtimeService {
  private connection: HubConnection | null = null;
  private connecting = false;

  readonly connected = signal(false);
  readonly parkingVersion = signal(0);
  readonly registrationVersion = signal(0);

  async connect(): Promise<void> {
    if (
      this.connecting ||
      (this.connection && this.connection.state !== HubConnectionState.Disconnected)
    ) {
      return;
    }

    this.connecting = true;
    try {
      const conn =
        this.connection ??
        new HubConnectionBuilder()
          .withUrl('/hubs/operations', { withCredentials: true })
          .withAutomaticReconnect([0, 2000, 5000, 10000, 30000])
          .configureLogging(LogLevel.Warning)
          .build();

      if (!this.connection) {
        conn.on('ParkingUpdated', () => {
          this.parkingVersion.update((v) => v + 1);
        });
        conn.on('RegistrationsUpdated', () => {
          this.registrationVersion.update((v) => v + 1);
        });
        conn.onreconnecting(() => this.connected.set(false));
        conn.onreconnected(() => {
          this.connected.set(true);
          // Tải lại một lần sau khi khôi phục kết nối để không lỡ sự kiện trong lúc mất mạng
          this.parkingVersion.update((v) => v + 1);
          this.registrationVersion.update((v) => v + 1);
        });
        conn.onclose(() => this.connected.set(false));
        this.connection = conn;
      }

      await conn.start();
      this.connected.set(true);
    } catch {
      // Nếu trình duyệt hoặc mạng tạm thời không mở được WebSocket, giữ trạng thái im lặng và cho người dùng làm mới thủ công
      this.connected.set(false);
    } finally {
      this.connecting = false;
    }
  }

  async disconnect(): Promise<void> {
    const conn = this.connection;
    this.connection = null;
    this.connected.set(false);
    if (conn && conn.state !== HubConnectionState.Disconnected) {
      try {
        await conn.stop();
      } catch {
        // Bỏ qua lỗi khi đóng kết nối
      }
    }
  }
}
