// Stand-in for a SignalR HubConnection (@microsoft/signalr) so the mock can show live updates without a server.
// Same shape as the real client: on/off, start/stop, onreconnecting/onreconnected, state. In Angular this becomes
// `new HubConnectionBuilder().withUrl('/hubs/customer', { accessTokenFactory }).withAutomaticReconnect().build()`.
(function () {
  const sleep = ms => new Promise(r => setTimeout(r, ms));

  class FakeHubConnection {
    constructor(url) {
      this.url = url;
      this.state = 'Disconnected'; // Disconnected | Connecting | Connected | Reconnecting
      this.handlers = {};
      this.stateListeners = [];
    }

    on(eventName, handler) { (this.handlers[eventName] ||= []).push(handler); }

    off(eventName, handler) { this.handlers[eventName] = (this.handlers[eventName] || []).filter(h => h !== handler); }

    onstatechange(listener) { this.stateListeners.push(listener); }

    async start() {
      this.setState('Connecting');
      await sleep(500);
      this.setState('Connected');
    }

    async stop() { this.setState('Disconnected'); }

    setState(state) {
      this.state = state;
      this.stateListeners.forEach(l => l(state));
    }

    // --- mock only: the simulator raises server events locally -----------------------------------------------
    emit(eventName, payload) {
      if (this.state !== 'Connected') return false; // a dropped connection misses events; the app re-reads on reconnect
      (this.handlers[eventName] || []).forEach(h => h(payload));
      return true;
    }

    async simulateDrop(ms = 3000) {
      this.setState('Reconnecting');
      await sleep(ms);
      this.setState('Connected');
    }
  }

  window.FakeHubConnection = FakeHubConnection;
})();
