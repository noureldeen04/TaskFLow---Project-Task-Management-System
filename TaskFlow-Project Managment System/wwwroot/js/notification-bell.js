(() => {
    const bell = document.querySelector('[data-notification-hub]');
    if (!bell || !window.signalR) return;

    const connection = new window.signalR.HubConnectionBuilder()
        .withUrl(bell.dataset.notificationHub)
        .withAutomaticReconnect()
        .build();

    connection.on('NotificationReceived', () => {
        if (!bell.querySelector('.tf-notification-dot')) {
            const dot = document.createElement('span');
            dot.className = 'tf-notification-dot';
            dot.setAttribute('aria-hidden', 'true');
            bell.append(dot);
        }
        bell.setAttribute('aria-label', 'Unread notifications');
    });
    connection.start().catch(() => {
        // Persisted notifications are still available on the notification page.
    });
})();
