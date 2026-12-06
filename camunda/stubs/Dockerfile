# Stand-in workers for process steps without an implementation yet (see worker.py). Standard library only.
FROM python:3.12.8-alpine3.21
WORKDIR /app
COPY worker.py .
USER nobody
CMD ["python", "-u", "worker.py"]
