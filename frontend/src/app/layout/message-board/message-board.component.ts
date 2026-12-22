import { Component, inject } from '@angular/core';
import { Message, MessagesService } from '@core/messages';

export type MessageKind = 'info' | 'success' | 'warning' | 'danger';

@Component({
  selector: 'app-message-board',
  templateUrl: './message-board.component.html',
  styleUrl: './message-board.component.scss',
})
export class MessageBoardComponent {
  private readonly messagesService = inject(MessagesService);

  readonly messages = this.messagesService.messages;
  readonly loading = this.messagesService.loading;
  readonly error = this.messagesService.error;

  closeBoard(): void {
    this.messagesService.toggleBoardVisible();
  }

  formatTime(value: string): string {
    const date = new Date(value);
    return Number.isNaN(date.getTime()) ? value : date.toLocaleString();
  }

  kindFor(message: Message): MessageKind {
    const type = (message.type || '').toLowerCase();
    const text = message.text.toLowerCase();
    if (type === 'error' || type === 'danger' || text.includes('removed') || text.includes('error') || text.includes('failed')) {
      return 'danger';
    }
    if (type === 'warning' || text.includes('blocked') || text.includes('warning')) {
      return 'warning';
    }
    if (type === 'success' || text.includes('released') || text.includes('created')) {
      return 'success';
    }
    return 'info';
  }

  iconFor(message: Message): string {
    const kind = this.kindFor(message);
    const text = message.text.toLowerCase();
    if (text.includes('station')) {
      return kind === 'warning'
        ? 'assets/icons/msg-icon-station-warning.svg'
        : 'assets/icons/msg-station.svg';
    }
    if (text.includes('user')) {
      return 'assets/icons/msg-user.svg';
    }
    if (kind === 'danger') {
      return 'assets/icons/msg-icon-error-mask.svg';
    }
    return 'assets/icons/msg-success.svg';
  }
}
